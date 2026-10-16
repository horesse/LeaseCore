using LeaseCore.Infrastructure.Persistence;
using LeaseCore.Infrastructure.Tenancy;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace LeaseCore.Api.IntegrationTests;

/// <summary>
/// The migrator (docs/operations.md) over the test companies' databases. Only the migrations run here: the seeders and
/// OpenFGA's tuples belong to the other tests, which run at the same time.
/// </summary>
public sealed class MigrationWavesTests(ApiFixture api)
{
    [Fact]
    public async Task The_canary_goes_first_and_the_companies_migrated_at_start_are_up_to_date()
    {
        var tenants = Catalog();
        var waves = Waves(new TenantCatalog(tenants), canary: ApiFixture.NemanTenant);

        var report = await waves.RunAsync(TestContext.Current.CancellationToken);

        Assert.Equal(0, report.ExitCode);
        Assert.Equal(tenants.Count, report.UpToDate);
        Assert.Equal((ApiFixture.NemanTenant, 1, MigrationOutcome.UpToDate), (report.Tenants[0].Tenant, report.Tenants[0].Wave, report.Tenants[0].Outcome));
        Assert.Empty(report.Tenants[0].Migrations);
    }

    [Fact]
    public async Task A_failed_wave_is_the_last_one_and_the_job_fails()
    {
        var demo = Catalog().Single(t => t.Id == ApiFixture.DemoTenant);
        // A server that does not answer (a missing database would be created by EF's migration, as dotnet ef does).
        var missing = new LeaseCoreTenant
        {
            Id = "gone",
            Identifier = "gone",
            Name = "Сервер недоступен",
            Bucket = "gone",
            ConnectionString = new NpgsqlConnectionStringBuilder(demo.ConnectionString) { Port = 1, Timeout = 3 }.ConnectionString,
        };
        var after = Catalog().Single(t => t.Id == ApiFixture.NemanTenant);
        var waves = Waves(new TenantCatalog([demo, missing, after]), canary: demo.Id);

        var report = await waves.RunAsync(TestContext.Current.CancellationToken);

        Assert.Equal(1, report.ExitCode);
        Assert.Equal(
            [(demo.Id, MigrationOutcome.UpToDate), (missing.Id, MigrationOutcome.Failed), (after.Id, MigrationOutcome.NotReached)],
            report.Tenants.Select(t => (t.Tenant, t.Outcome)));
        Assert.False(string.IsNullOrEmpty(report.Tenants[1].Error));
        Assert.Equal(0, report.Tenants[2].Wave);
    }

    /// <summary>The companies of the fixture; the ones PlatformTests add may be half-prepared at this moment.</summary>
    private List<LeaseCoreTenant> Catalog() =>
    [
        .. api.Factory.Services.GetRequiredService<TenantCatalog>().All
            .Where(t => t.Id is ApiFixture.DemoTenant or ApiFixture.NemanTenant or ApiFixture.LidaTenant),
    ];

    private MigrationWaves Waves(TenantCatalog catalog, string canary)
    {
        var services = api.Factory.Services;
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Database:Seed"] = "false",
            ["Authorization:ReconcileOnStart"] = "false",
            ["Migrator:Canary"] = canary,
            ["Migrator:BatchSize"] = "1",
        }).Build();
        var initializer = new TenantInitializer(
            services, services.GetServices<IModuleDatabase>(), services.GetRequiredService<CurrentTenant>(), configuration,
            NullLogger<TenantInitializer>.Instance);
        return new MigrationWaves(initializer, catalog, configuration, TimeProvider.System, NullLogger<MigrationWaves>.Instance);
    }
}
