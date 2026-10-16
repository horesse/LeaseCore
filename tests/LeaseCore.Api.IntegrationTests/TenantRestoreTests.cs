extern alias platform;

using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using platform::LeaseCore.Platform.Api.Endpoints;
using Wolverine;
using PlatformStatus = platform::LeaseCore.Platform.Api.Domain.TenantStatus;
using PurgeRestoreLeftovers = platform::LeaseCore.Platform.Api.Backups.PurgeRestoreLeftovers;
using RestoreMode = platform::LeaseCore.Platform.Api.Backups.RestoreMode;
using RestoreStep = platform::LeaseCore.Platform.Api.Backups.RestoreStep;

namespace LeaseCore.Api.IntegrationTests;

/// <summary>
/// A company's database restored at a moment (docs/operations.md, «Восстановление на момент времени»): the copy beside the
/// current database stays read-only, a replacement brings the copy's schema up through LeaseCore and switches the company
/// to it, and the purge drops what the restores left past their keeping. The copy itself comes from <see cref="FakeClusterBackups"/>.
/// </summary>
public sealed class TenantRestoreTests(ApiFixture api)
{
    [Fact]
    public async Task A_copy_beside_stays_read_only_and_the_company_keeps_its_database()
    {
        using var platform = await api.CreatePlatformClientAsync();
        var tenant = await CreateAsync(platform);

        var backups = await platform.GetJson<ClusterBackupsDto>($"/api/tenants/{tenant.Id}/backups");
        Assert.True(backups.Configured, backups.Error);
        Assert.True(backups.Archiving);
        Assert.NotNull(backups.WindowFrom);

        // Outside the window, without a reason, or by an officer of finance: refused.
        using var finance = await api.CreatePlatformClientAsync("finance.officer");
        var at = DateTimeOffset.UtcNow.AddMinutes(-1);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await platform.PostJson(
            $"/api/tenants/{tenant.Id}/restore", new RestoreTenantRequest(backups.WindowFrom!.Value.AddDays(-1), RestoreMode.Beside, "проверка"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await platform.PostJson($"/api/tenants/{tenant.Id}/restore", new RestoreTenantRequest(at, RestoreMode.Beside, " "))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await finance.PostJson($"/api/tenants/{tenant.Id}/restore", new RestoreTenantRequest(at, RestoreMode.Beside, "проверка"))).StatusCode);

        var started = await platform.PostJson($"/api/tenants/{tenant.Id}/restore", new RestoreTenantRequest(at, RestoreMode.Beside, "Сверка удалённого договора"));
        Assert.Equal(HttpStatusCode.Accepted, started.StatusCode);
        var done = await WaitAsync(platform, tenant.Id, c => c.Restore is { Active: false } || c.Restore?.Error is not null);

        var restore = done.Restore!;
        Assert.Null(restore.Error);
        Assert.Equal(RestoreStep.Done, restore.Step);
        Assert.StartsWith(tenant.Database + "_", restore.CopyDatabase, StringComparison.Ordinal);
        Assert.NotNull(restore.KeepUntil);
        Assert.Equal(tenant.Database, done.Database);
        Assert.Null(done.Maintenance);
        Assert.Equal("on", await ScalarAsync(api.ClusterDatabase("shared", restore.CopyDatabase), "show default_transaction_read_only"));
        Assert.Equal("off", await ScalarAsync(api.ClusterDatabase("shared", tenant.Database), "show default_transaction_read_only"));
        Assert.Contains(done.Journal, j => j.Action == "tenant.restore" && j.Details.Contains("Сверка удалённого договора", StringComparison.Ordinal));
        Assert.Contains(done.Journal, j => j.Action == "tenant.restore" && j.Details.Contains("поднята рядом", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_replacement_switches_the_company_to_the_copy_and_the_purge_drops_the_old_database()
    {
        using var platform = await api.CreatePlatformClientAsync();
        var tenant = await CreateAsync(platform);

        var started = await platform.PostJson(
            $"/api/tenants/{tenant.Id}/restore", new RestoreTenantRequest(DateTimeOffset.UtcNow.AddMinutes(-2), RestoreMode.Replace, "Ошибочная массовая правка"));
        Assert.Equal(HttpStatusCode.Accepted, started.StatusCode);
        await WaitAsync(platform, tenant.Id, c => c.Restore is { Active: false } || c.Restore?.Error is not null);

        // The card reads the company and its restore one after the other: the poll that saw the restore done may have
        // read the company just before the switch committed, the next one reads both after it.
        var done = await platform.GetJson<TenantCardDto>($"/api/tenants/{tenant.Id}");

        var restore = done.Restore!;
        Assert.Null(restore.Error);
        Assert.Equal(RestoreStep.Done, restore.Step);
        Assert.Equal(restore.CopyDatabase, done.Database);
        Assert.Null(done.Maintenance);
        Assert.Equal("on", await ScalarAsync(api.ClusterDatabase("shared", tenant.Database), "show default_transaction_read_only"));
        Assert.Equal("off", await ScalarAsync(api.ClusterDatabase("shared", restore.CopyDatabase), "show default_transaction_read_only"));
        Assert.Contains(done.Journal, j => j.Action == "tenant.restore" && j.Details.Contains("обновил схему", StringComparison.Ordinal));
        Assert.Contains(done.Journal, j => j.Action == "tenant.restore" && j.Details.Contains("работает на копии", StringComparison.Ordinal));

        // Past the keeping, the purge drops the replaced database and never the one the company works on.
        await using (var catalog = new NpgsqlConnection(api.ClusterDatabase("shared", "leasecore_platform")))
        {
            await catalog.OpenAsync(TestContext.Current.CancellationToken);
            await using var expire = new NpgsqlCommand("update catalog.restores set keep_until = now() - interval '1 day' where id = @id", catalog);
            expire.Parameters.AddWithValue("id", restore.Id);
            await expire.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        }

        using (var scope = api.Platform.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<IMessageBus>().InvokeAsync(new PurgeRestoreLeftovers(), TestContext.Current.CancellationToken);
        }

        Assert.Equal(0L, await ScalarAsync(api.ClusterDatabase("shared", "postgres"), $"select count(*) from pg_database where datname = '{tenant.Database}'"));
        Assert.Equal(1L, await ScalarAsync(api.ClusterDatabase("shared", "postgres"), $"select count(*) from pg_database where datname = '{restore.CopyDatabase}'"));
    }

    private static async Task<TenantCardDto> CreateAsync(HttpClient platform)
    {
        var id = $"r{Guid.NewGuid():N}"[..12];
        (await platform.PostJson("/api/tenants", new CreateTenantRequest(
            id, $"Лизинг {id}", "start", new AdministratorDto($"{id}.admin@leasecore.local", "Жук", "Ольга", null, null)))).EnsureSuccessStatusCode();
        var prepared = await WaitAsync(platform, id, c => c.Status != PlatformStatus.Provisioning || c.Provisioning?.Error is not null);
        Assert.Null(prepared.Provisioning?.Error);
        return prepared;
    }

    /// <summary>The preparation and the schema of the copy run every module's migrations: longer than a request.</summary>
    private static async Task<TenantCardDto> WaitAsync(HttpClient platform, string id, Func<TenantCardDto, bool> done)
    {
        var deadline = DateTime.UtcNow.AddMinutes(3);
        while (true)
        {
            var card = await platform.GetJson<TenantCardDto>($"/api/tenants/{id}");
            if (done(card) || DateTime.UtcNow > deadline)
            {
                return card;
            }

            await Task.Delay(500, TestContext.Current.CancellationToken);
        }
    }

    private static async Task<object?> ScalarAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        return await command.ExecuteScalarAsync(TestContext.Current.CancellationToken);
    }
}
