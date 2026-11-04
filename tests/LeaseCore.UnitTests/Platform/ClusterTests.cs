using LeaseCore.Platform.Api.Domain;
using LeaseCore.SharedKernel.Errors;

namespace LeaseCore.UnitTests.Platform;

/// <summary>The registry of the database clusters and where a new company's database goes (docs/operations.md).</summary>
public sealed class ClusterTests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 16, 12, 0, 0, TimeSpan.Zero);

    private static Cluster Shared(string id, int max, bool accepts = true) =>
        Cluster.Register(id, id, ClusterTier.Shared, null, null, max, accepts, null, Now, "platform.owner");

    [Fact]
    public void A_new_company_goes_to_the_least_full_shared_cluster_that_takes_companies()
    {
        Cluster[] clusters =
        [
            Shared("a", 10), Shared("b", 40), Shared("closed", 100, accepts: false),
            Cluster.Register("own", "Свой", ClusterTier.Dedicated, null, null, 1, false, null, Now, "platform.owner"),
        ];

        var chosen = ClusterPlacement.Choose(clusters, new Dictionary<string, int> { ["a"] = 5, ["b"] = 10 });

        Assert.Equal("b", chosen?.Id);
    }

    [Fact]
    public void No_cluster_is_chosen_when_the_shared_ones_are_full()
    {
        var chosen = ClusterPlacement.Choose([Shared("a", 2)], new Dictionary<string, int> { ["a"] = 2 });

        Assert.Null(chosen);
    }

    [Theory]
    [InlineData(ClusterTier.Dedicated)]
    [InlineData(ClusterTier.TenantServer)]
    public void A_cluster_of_one_company_holds_one_database_and_takes_no_new_ones(ClusterTier tier)
    {
        Assert.Throws<DomainException>(() => Cluster.Register("own", "Свой", tier, null, null, 5, false, null, Now, "platform.owner"));
        Assert.Throws<DomainException>(() => Cluster.Register("own", "Свой", tier, null, null, 1, true, null, Now, "platform.owner"));
    }

    [Fact]
    public void A_configured_cluster_joins_the_registry_as_a_dedicated_one_and_the_shared_one_as_shared()
    {
        Assert.Equal(ClusterTier.Dedicated, Cluster.Configured("second", Now).Tier);
        Assert.False(Cluster.Configured("second", Now).AcceptsTenants);
        Assert.Equal(ClusterTier.Shared, Cluster.Configured(Tenant.SharedCluster, Now).Tier);
    }

    [Fact]
    public void A_moved_company_keeps_its_database_name_on_the_new_cluster_and_leaves_maintenance()
    {
        var plan = FeatureCatalog.DefaultPlans().First();
        var tenant = Tenant.Register("brest", "Брест Лизинг", plan, new("admin@brest.by", "Ковалёв", "Игорь"), Now, "tenants.manager");

        tenant.StartMaintenance("Переносим базу");
        Assert.Equal("Переносим базу", tenant.ToRecord().Maintenance);
        tenant.Relocate("second", tenant.Database);
        tenant.EndMaintenance();

        Assert.Equal("second", tenant.ToRecord().Cluster);
        Assert.Null(tenant.ToRecord().Maintenance);
    }

    [Theory]
    [InlineData("pg-2-pooler.internal:5432")]
    [InlineData(" postgres-pooler-service:6432 ")]
    public void The_pool_of_a_cluster_is_its_host_and_port(string address)
    {
        var cluster = Shared("a", 10);

        cluster.UsePooler(address);

        Assert.Equal(address.Trim(), cluster.Pooler);
    }

    [Theory]
    [InlineData("pooler")]
    [InlineData("Host=pooler;Port=5432")]
    [InlineData("pooler:port")]
    public void A_pool_without_a_port_or_with_a_connection_string_is_refused(string address) =>
        Assert.Throws<DomainException>(() => Shared("a", 10).UsePooler(address));

    [Fact]
    public void An_empty_pool_goes_back_to_the_deployment_s()
    {
        var cluster = Shared("a", 10);
        cluster.UsePooler("pooler:5432");

        cluster.UsePooler(" ");

        Assert.Null(cluster.Pooler);
    }
}
