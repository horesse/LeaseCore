using System.Reflection;
using LeaseCore.Messaging;
using LeaseCore.SharedKernel.Messaging;

namespace LeaseCore.ArchitectureTests;

/// <summary>
/// Integration events travel through Kafka (docs/kafka.md). Wolverine drops a message nobody is subscribed to without a word,
/// so an event missing from <see cref="IntegrationTopics"/> would silently go nowhere: the catalog and the events must agree.
/// </summary>
public sealed class IntegrationEventTests
{
    private static readonly Assembly[] EventAssemblies = [.. Solution.Contracts, Solution.Infrastructure];

    private static Type[] DeclaredEvents => EventAssemblies
        .SelectMany(a => a.GetTypes())
        .Where(t => t is { IsClass: true, IsAbstract: false } && typeof(IIntegrationEvent).IsAssignableFrom(t))
        .ToArray();

    [Fact]
    public void Every_integration_event_has_a_topic()
    {
        var catalogued = IntegrationTopics.All.SelectMany(t => t.Events).Select(e => e.Type).ToHashSet();

        var missing = DeclaredEvents.Where(e => !catalogued.Contains(e)).Select(e => e.FullName).ToList();

        Assert.True(missing.Count == 0, $"Add to IntegrationTopics: {string.Join(", ", missing)}.");
    }

    [Fact]
    public void Every_event_in_the_catalog_is_marked_and_on_one_topic_only()
    {
        var events = IntegrationTopics.All.SelectMany(t => t.Events).Select(e => e.Type).ToList();

        var unmarked = events.Where(e => !typeof(IIntegrationEvent).IsAssignableFrom(e)).Select(e => e.FullName).ToList();
        var twice = events.GroupBy(e => e).Where(g => g.Count() > 1).Select(g => g.Key.FullName).ToList();

        Assert.True(unmarked.Count == 0, $"Not IIntegrationEvent: {string.Join(", ", unmarked)}.");
        Assert.True(twice.Count == 0, $"On more than one topic: {string.Join(", ", twice)}.");
    }

    [Fact]
    public void Topics_are_named_leasecore_module_events_and_have_partitions()
    {
        Assert.All(IntegrationTopics.All, t =>
        {
            Assert.Matches(@"^leasecore\.[a-z-]+\.events$", t.Name);
            Assert.InRange(t.Partitions, 1, 12);
            Assert.NotEmpty(t.Events);
        });
        Assert.Equal(IntegrationTopics.All.Count, IntegrationTopics.All.Select(t => t.Name).Distinct().Count());
    }

    [Fact]
    public void Contracts_do_not_know_about_kafka()
    {
        var result = NetArchTest.Rules.Types.InAssemblies(Solution.Contracts)
            .ShouldNot()
            .HaveDependencyOnAny("Confluent.Kafka", "Wolverine.Kafka", "LeaseCore.Messaging")
            .GetResult();

        Assert.True(result.IsSuccessful, string.Join(", ", result.FailingTypeNames ?? []));
    }

    [Fact]
    public void Modules_do_not_reference_the_messaging_composition_project()
    {
        var violations = Solution.Modules
            .Where(m => m.GetReferencedAssemblies().Any(r => r.Name == "LeaseCore.Messaging"))
            .Select(m => m.Name())
            .ToList();

        Assert.True(violations.Count == 0, $"Only the composition root knows the topology: {string.Join(", ", violations)}.");
    }

    [Fact]
    public void Settings_for_a_cluster_replicate_to_all_brokers_and_require_all_but_one_in_sync()
    {
        var topic = IntegrationTopics.All[0];

        var single = topic.SettingsFor(1);
        var cluster = topic.SettingsFor(3);

        Assert.Equal((1, "1"), (single.ReplicationFactor, single.Config["min.insync.replicas"]));
        Assert.Equal((3, "2"), (cluster.ReplicationFactor, cluster.Config["min.insync.replicas"]));
        Assert.Equal("false", cluster.Config["unclean.leader.election.enable"]);
    }
}
