extern alias platform;

using System.Net;
using System.Text;
using LeaseCore.Infrastructure.Authorization;
using LeaseCore.Infrastructure.Files;
using LeaseCore.Infrastructure.Tenancy;
using LeaseCore.Search.Index;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using platform::LeaseCore.Platform.Api.Endpoints;
using Wolverine;
using DeletionStep = platform::LeaseCore.Platform.Api.Provisioning.DeletionStep;
using PlatformStatus = platform::LeaseCore.Platform.Api.Domain.TenantStatus;
using PurgeClosedTenants = platform::LeaseCore.Platform.Api.Provisioning.PurgeClosedTenants;

namespace LeaseCore.Api.IntegrationTests;

/// <summary>
/// The deletion of a closed company's data (docs/platform.md, «Удаление компании»): LeaseCore removes its bucket, its
/// OpenFGA store and its contract index, every process forgets it, the platform drops its database and its Keycloak
/// organization with the accounts; the catalog keeps the record without the administrator's personal data.
/// </summary>
public sealed class TenantDeletionTests(ApiFixture api)
{
    [Fact]
    public async Task The_owner_deletes_a_closed_company_and_nothing_of_its_data_is_left()
    {
        using var platform = await api.CreatePlatformClientAsync();
        using var manager = await api.CreatePlatformClientAsync("tenants.manager");
        var tenant = await CreateAsync(platform);
        var file = await PutFileAsync(tenant.Id);
        var elastic = api.Factory.Services.GetRequiredService<ElasticsearchClient>();
        await elastic.SendAsync(HttpMethod.Put, $"{tenant.Id}-contracts-v1", null, TestContext.Current.CancellationToken);
        // A company whose code starts like this one's keeps its index.
        await elastic.SendAsync(HttpMethod.Put, $"{tenant.Id}-west-contracts-v1", null, TestContext.Current.CancellationToken);
        var store = api.Factory.Services.GetRequiredService<AccessStore>();
        var storeName = store.StoreName(api.Factory.Services.GetRequiredService<TenantCatalog>().Find(tenant.Id)!);
        Assert.True(await StoreExistsAsync(storeName));

        // A working company is not deleted, a wrong code does not confirm it, a manager of the companies may not.
        Assert.False(tenant.CanDelete);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await platform.PostJson($"/api/tenants/{tenant.Id}/deletion", new DeleteTenantRequest(tenant.Id))).StatusCode);
        (await platform.PostJson($"/api/tenants/{tenant.Id}/status", new ChangeStatusRequest(PlatformStatus.Disabled, "Договор расторгнут"))).EnsureSuccessStatusCode();
        Assert.True((await platform.GetJson<TenantCardDto>($"/api/tenants/{tenant.Id}")).CanDelete);
        Assert.False((await manager.GetJson<TenantCardDto>($"/api/tenants/{tenant.Id}")).CanDelete);
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.PostJson($"/api/tenants/{tenant.Id}/deletion", new DeleteTenantRequest(tenant.Id))).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await platform.PostJson($"/api/tenants/{tenant.Id}/deletion", new DeleteTenantRequest("other"))).StatusCode);

        Assert.Equal(HttpStatusCode.Accepted, (await platform.PostJson($"/api/tenants/{tenant.Id}/deletion", new DeleteTenantRequest(tenant.Id))).StatusCode);
        var deleted = await WaitAsync(platform, tenant.Id, c => c.Deletion is { Step: DeletionStep.Done } || c.Deletion?.Error is not null);

        var deletion = deleted.Deletion!;
        Assert.Null(deletion.Error);
        Assert.Equal(DeletionStep.Done, deletion.Step);
        Assert.Equal(PlatformStatus.Deleted, deleted.Status);
        Assert.Contains($"shared/{tenant.Database}", deletion.Databases);
        Assert.True(deletion.Accounts >= 1, "the first administrator's account goes with the organization");
        Assert.Null(deleted.Administrator);
        Assert.Contains(deleted.Journal, j => j.Action == "tenant.deletion" && j.Details.Contains("данные компании удалены", StringComparison.Ordinal));

        Assert.Equal(0L, await ScalarAsync(api.ClusterDatabase("shared", "postgres"), $"select count(*) from pg_database where datname = '{tenant.Database}'"));
        Assert.Null(api.Factory.Services.GetRequiredService<TenantCatalog>().Find(tenant.Id));
        Assert.False(await StoreExistsAsync(storeName));
        Assert.False(await elastic.ExistsAsync($"{tenant.Id}-contracts-v1", TestContext.Current.CancellationToken));
        Assert.True(await elastic.ExistsAsync($"{tenant.Id}-west-contracts-v1", TestContext.Current.CancellationToken));
        Assert.False(await BucketExistsAsync(file.Bucket));
        Assert.DoesNotContain(await platform.GetJson<List<TenantRowDto>>("/api/tenants"), t => t.Id == tenant.Id);

        // Done is done: nothing to repeat, nothing to delete again.
        Assert.Equal(HttpStatusCode.Conflict, (await platform.PostJson($"/api/tenants/{tenant.Id}/deletion/retry", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await platform.PostJson($"/api/tenants/{tenant.Id}/deletion", new DeleteTenantRequest(tenant.Id))).StatusCode);
        await elastic.SendAsync(HttpMethod.Delete, $"{tenant.Id}-west-contracts-v1", null, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task The_day_s_sweep_deletes_a_company_closed_past_its_keeping_and_leaves_a_recently_closed_one()
    {
        using var platform = await api.CreatePlatformClientAsync();
        var expired = await CreateAsync(platform);
        var recent = await CreateAsync(platform);
        foreach (var tenant in new[] { expired, recent })
        {
            (await platform.PostJson($"/api/tenants/{tenant.Id}/status", new ChangeStatusRequest(PlatformStatus.Disabled, "Договор расторгнут"))).EnsureSuccessStatusCode();
        }

        await ScalarAsync(api.PlatformDatabase, $"update catalog.tenants set data_kept_until = current_date - 1 where id = '{expired.Id}'");
        using (var scope = api.Platform.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<IMessageBus>().InvokeAsync(new PurgeClosedTenants(), TestContext.Current.CancellationToken);
        }

        var deleted = await WaitAsync(platform, expired.Id, c => c.Deletion is { Step: DeletionStep.Done } || c.Deletion?.Error is not null);
        Assert.Null(deleted.Deletion!.Error);
        Assert.Equal(PlatformStatus.Deleted, deleted.Status);
        Assert.Contains("срок хранения данных истёк", deleted.Deletion.Why, StringComparison.Ordinal);
        Assert.Equal("platform", deleted.Deletion.StartedBy);

        var kept = await platform.GetJson<TenantCardDto>($"/api/tenants/{recent.Id}");
        Assert.Null(kept.Deletion);
        Assert.Equal(PlatformStatus.Disabled, kept.Status);
        Assert.Equal(1L, await ScalarAsync(api.ClusterDatabase("shared", "postgres"), $"select count(*) from pg_database where datname = '{recent.Database}'"));
    }

    private static async Task<TenantCardDto> CreateAsync(HttpClient platform)
    {
        var id = $"d{Guid.NewGuid():N}"[..12];
        (await platform.PostJson("/api/tenants", new CreateTenantRequest(
            id, $"Лизинг {id}", "start", new AdministratorDto($"{id}.admin@leasecore.local", "Жук", "Ольга", null, null)))).EnsureSuccessStatusCode();
        var prepared = await WaitAsync(platform, id, c => c.Status != PlatformStatus.Provisioning || c.Provisioning?.Error is not null);
        Assert.Null(prepared.Provisioning?.Error);
        return prepared;
    }

    /// <summary>A file in the company's bucket, as an upload would put it.</summary>
    private async Task<LeaseCoreTenant> PutFileAsync(string tenantId)
    {
        var tenants = api.Factory.Services.GetRequiredService<CurrentTenant>();
        var tenant = tenants.All.Single(t => t.Id == tenantId);
        using (tenants.Use(tenant))
        {
            using var content = new MemoryStream(Encoding.UTF8.GetBytes("договор"));
            await api.Factory.Services.GetRequiredService<IFileStorage>().PutAsync("files/1", content, "text/plain", TestContext.Current.CancellationToken);
        }

        Assert.True(await BucketExistsAsync(tenant.Bucket));
        return tenant;
    }

    private async Task<bool> BucketExistsAsync(string bucket)
    {
        var tenants = api.Factory.Services.GetRequiredService<CurrentTenant>();
        using (tenants.Use(new LeaseCoreTenant { Id = "probe", Identifier = "probe", Name = "probe", ConnectionString = "Host=none", Bucket = bucket }))
        {
            try
            {
                await api.Factory.Services.GetRequiredService<IFileStorage>().UsedBytesAsync(TestContext.Current.CancellationToken);
                using var opened = await api.Factory.Services.GetRequiredService<IFileStorage>().OpenAsync("files/1", TestContext.Current.CancellationToken);
                return true;
            }
            catch (Amazon.S3.AmazonS3Exception e) when (e.StatusCode == HttpStatusCode.NotFound)
            {
                return false;
            }
        }
    }

    private async Task<bool> StoreExistsAsync(string name)
    {
        using var http = new HttpClient { BaseAddress = api.OpenFgaAddress };
        var stores = await http.GetJson<OpenFgaStores>("/stores?page_size=100");
        return stores.Stores.Any(s => s.Name == name);
    }

    /// <summary>The preparation runs every module's migrations: longer than a request.</summary>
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

    private sealed record OpenFgaStores(List<OpenFgaStore> Stores);

    private sealed record OpenFgaStore(string Id, string Name);
}
