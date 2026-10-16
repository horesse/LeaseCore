using LeaseCore.Infrastructure.Hosting;
using LeaseCore.Infrastructure.Persistence;
using LeaseCore.Infrastructure.Tenancy;
using Microsoft.Extensions.Configuration;

namespace LeaseCore.UnitTests.Infrastructure;

/// <summary>The migrator's order of companies (docs/operations.md): the canary alone, then batches.</summary>
public sealed class MigrationWavesTests
{
    [Fact]
    public void The_canary_goes_alone_and_the_rest_in_batches_in_the_catalog_order()
    {
        var tenants = Tenants("a", "b", "c", "d", "e", "f");

        var waves = MigrationWaves.Plan(tenants, "c", batchSize: 2);

        Assert.Equal(["c", "a,b", "d,e", "f"], waves.Select(w => string.Join(',', w.Select(t => t.Id))));
    }

    [Fact]
    public void Without_a_canary_the_first_company_is_it()
    {
        var waves = MigrationWaves.Plan(Tenants("a", "b", "c"), canary: null, batchSize: 10);

        Assert.Equal(["a"], waves[0].Select(t => t.Id));
        Assert.Equal(["b", "c"], waves[1].Select(t => t.Id));
    }

    [Fact]
    public void An_unknown_canary_stops_the_run_before_any_company()
    {
        var error = Assert.Throws<InvalidOperationException>(() => MigrationWaves.Plan(Tenants("a", "b"), "x", batchSize: 10));

        Assert.Contains("'x'", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void No_companies_no_waves() => Assert.Empty(MigrationWaves.Plan([], canary: null, batchSize: 10));

    [Fact]
    public void A_company_failed_or_not_reached_fails_the_job()
    {
        Assert.Equal(0, new MigrationReport([Migration(MigrationOutcome.Updated), Migration(MigrationOutcome.UpToDate)]).ExitCode);
        Assert.Equal(1, new MigrationReport([Migration(MigrationOutcome.Updated), Migration(MigrationOutcome.Failed)]).ExitCode);
        Assert.Equal(1, new MigrationReport([Migration(MigrationOutcome.NotReached)]).ExitCode);
    }

    [Theory]
    [InlineData(null, HostRole.All)]
    [InlineData("", HostRole.All)]
    [InlineData("api", HostRole.Api)]
    [InlineData("Worker", HostRole.Worker)]
    [InlineData("MIGRATOR", HostRole.Migrator)]
    public void The_role_comes_from_the_configuration(string? value, HostRole role)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection([new(HostRoles.Key, value)]).Build();

        Assert.Equal(role, HostRoles.Of(configuration));
    }

    [Theory]
    [InlineData("web")]
    [InlineData("7")]
    public void An_unknown_role_stops_the_start(string value)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection([new(HostRoles.Key, value)]).Build();

        Assert.Throws<InvalidOperationException>(() => HostRoles.Of(configuration));
    }

    private static TenantMigration Migration(MigrationOutcome outcome) => new("a", 1, outcome, [], null);

    private static LeaseCoreTenant[] Tenants(params string[] ids) =>
        [.. ids.Select(id => new LeaseCoreTenant { Id = id, Identifier = id, Name = id, ConnectionString = $"Database={id}", Bucket = id })];
}
