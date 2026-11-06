extern alias platform;

using LeaseCore.Infrastructure.Secrets;
using LeaseCore.Infrastructure.Tenancy;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using platform::LeaseCore.Platform.Api.Endpoints;
using Wolverine;
using AssignTenantRoles = platform::LeaseCore.Platform.Api.Provisioning.AssignTenantRoles;
using PlatformStatus = platform::LeaseCore.Platform.Api.Domain.TenantStatus;

namespace LeaseCore.Api.IntegrationTests;

/// <summary>
/// The company's own PostgreSQL role (docs/multitenancy.md, «Роль на компанию»): it owns the company's database, LeaseCore
/// logs in as it with the password from OpenBao, and its connection string opens no other company's database.
/// </summary>
public sealed class TenantRoleTests(ApiFixture api)
{
    [Fact]
    public async Task A_prepared_company_works_as_its_own_role_and_its_password_opens_no_other_database()
    {
        using var platform = await api.CreatePlatformClientAsync("tenants.manager");
        var card = await CreateAsync(platform);
        var neighbour = await CreateAsync(platform);
        var role = TenantSecrets.RoleOf(card.Id);

        // LeaseCore's connection is the role's, through the pool, with the password the platform put into OpenBao.
        var tenant = await TenantAsync(card.Id, t => t.ConnectionString.Contains(role, StringComparison.Ordinal));
        var connection = new NpgsqlConnectionStringBuilder(tenant.ConnectionString);
        Assert.Equal(role, connection.Username);
        Assert.Equal(await PasswordAsync(card.Id), connection.Password);
        Assert.Equal(1, await ScalarAsync(tenant.ConnectionString, "select 1"));

        // The role owns the database and everything LeaseCore's migrations built in it.
        var admin = api.ClusterDatabase("shared", card.Database);
        Assert.Equal(role, await ScalarAsync(admin, "select pg_get_userbyid(datdba) from pg_database where datname = current_database()"));
        Assert.Equal(0L, await ScalarAsync(admin, NotTheRolesSql(role)));

        // The same password does not open the neighbour's database, on the server or through the pool.
        var stranger = new NpgsqlConnectionStringBuilder(api.ClusterDatabase("shared", neighbour.Database)) { Username = role, Password = connection.Password }.ConnectionString;
        var refused = await Assert.ThrowsAsync<PostgresException>(() => ScalarAsync(stranger, "select 1"));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, refused.SqlState);
        var pooled = new NpgsqlConnectionStringBuilder(tenant.ConnectionString) { Database = neighbour.Database }.ConnectionString;
        await Assert.ThrowsAnyAsync<NpgsqlException>(() => ScalarAsync(pooled, "select 1"));
    }

    [Fact]
    public async Task A_company_from_before_the_roles_gets_one_and_LeaseCore_switches_to_it()
    {
        using var platform = await api.CreatePlatformClientAsync("tenants.manager");
        var card = await CreateAsync(platform);
        var role = TenantSecrets.RoleOf(card.Id);
        await TenantAsync(card.Id, t => t.ConnectionString.Contains(role, StringComparison.Ordinal));

        // As before the roles: the cluster's user owns the database and everything in it, the catalog names no role.
        var admin = api.ClusterDatabase("shared", card.Database);
        await ExecuteAsync(admin, $"reassign owned by {role} to postgres");
        await ExecuteAsync(api.PlatformDatabase, $"update catalog.tenants set role = null where id = '{card.Id}'");
        Assert.NotEqual(0L, await ScalarAsync(admin, NotTheRolesSql(role)));

        await using (var scope = api.Platform.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<IMessageBus>().InvokeAsync(new AssignTenantRoles(), TestContext.Current.CancellationToken);
        }

        Assert.Equal(role, await ScalarAsync(api.PlatformDatabase, $"select role from catalog.tenants where id = '{card.Id}'"));
        Assert.Equal(role, await ScalarAsync(admin, "select pg_get_userbyid(datdba) from pg_database where datname = current_database()"));
        Assert.Equal(0L, await ScalarAsync(admin, NotTheRolesSql(role)));
        var tenant = await TenantAsync(card.Id, t => t.ConnectionString.Contains(role, StringComparison.Ordinal));
        Assert.Equal(1, await ScalarAsync(tenant.ConnectionString, "select 1"));
        var journal = await platform.GetJson<TenantCardDto>($"/api/tenants/{card.Id}");
        Assert.Contains(journal.Journal, j => j.Action == "tenant.role");
    }

    /// <summary>The tables, sequences, views and schemas of the company's database that another role owns.</summary>
    private static string NotTheRolesSql(string role) =>
        $"""
        select count(*) from pg_class c join pg_namespace n on n.oid = c.relnamespace
        where n.nspname not like 'pg\_%' and n.nspname <> 'information_schema' and c.relkind in ('r', 'p', 'v', 'm', 'S')
          and pg_get_userbyid(c.relowner) <> '{role}'
          and not exists (select 1 from pg_depend d where d.classid = 'pg_class'::regclass and d.objid = c.oid and d.deptype = 'e')
        """;

    private async Task<string> PasswordAsync(string tenantId)
    {
        using var http = new HttpClient();
        var store = new OpenBaoClient(OpenBaoConnection.Parse(api.PlatformOpenBao), http);
        var secret = await store.ReadAsync(TenantSecrets.DatabasePath(tenantId), TestContext.Current.CancellationToken);
        return secret!["password"];
    }

    private async Task<LeaseCoreTenant> TenantAsync(string id, Func<LeaseCoreTenant, bool> done)
    {
        var catalog = api.Factory.Services.GetRequiredService<TenantCatalog>();
        var deadline = DateTime.UtcNow.AddMinutes(1);
        while (catalog.Find(id) is not { } tenant || !done(tenant))
        {
            Assert.True(DateTime.UtcNow < deadline, "LeaseCore did not catch up with the platform within a minute");
            await Task.Delay(500, TestContext.Current.CancellationToken);
        }

        return catalog.Find(id)!;
    }

    private static async Task<TenantCardDto> CreateAsync(HttpClient platform)
    {
        var id = $"r{Guid.NewGuid():N}"[..12];
        (await platform.PostJson("/api/tenants", new CreateTenantRequest(
            id, $"Лизинг {id}", "start", new AdministratorDto($"{id}.admin@leasecore.local", "Жук", "Ольга", null, null)))).EnsureSuccessStatusCode();
        var deadline = DateTime.UtcNow.AddMinutes(3);
        while (true)
        {
            var card = await platform.GetJson<TenantCardDto>($"/api/tenants/{id}");
            if (card.Status != PlatformStatus.Provisioning || card.Provisioning?.Error is not null)
            {
                Assert.Null(card.Provisioning?.Error);
                return card;
            }

            Assert.True(DateTime.UtcNow < deadline, "the company was not prepared within three minutes");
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

    private static async Task ExecuteAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
    }
}
