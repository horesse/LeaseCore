using System.Reflection;
using LeaseCore.Api;
using LeaseCore.Infrastructure.Messaging;
using LeaseCore.SharedKernel.Messaging;

namespace LeaseCore.ArchitectureTests;

/// <summary>
/// Integration events travel through Kafka (docs/kafka.md) and each module declares its own topics in <c>AddXModule</c>.
/// Wolverine drops a message nobody is subscribed to without a word, so an event no module put on a topic would silently
/// go nowhere: the declarations and the events must agree.
/// </summary>
public sealed class IntegrationEventTests
{
    private static readonly Assembly[] EventAssemblies = [.. Solution.Contracts, Solution.Infrastructure];

    private static IReadOnlyList<IntegrationTopic> Declared => Modules.DeclaredTopics().Topics;

    private static Type[] DeclaredEvents => EventAssemblies
        .SelectMany(a => a.GetTypes())
        .Where(t => t is { IsClass: true, IsAbstract: false } && typeof(IIntegrationEvent).IsAssignableFrom(t))
        .ToArray();

    [Fact]
    public void Every_integration_event_is_on_a_topic_declared_by_a_module()
    {
        var onTopics = Declared.SelectMany(t => t.Events).Select(e => e.Type).ToHashSet();

        var missing = DeclaredEvents.Where(e => !onTopics.Contains(e)).Select(e => e.FullName).ToList();

        Assert.True(missing.Count == 0, $"Declare with AddIntegrationTopic in the module that publishes: {string.Join(", ", missing)}.");
    }

    [Fact]
    public void A_topic_carries_the_events_of_one_module()
    {
        // The registry refuses an event on two topics. Here a topic must not mix the contracts of two modules; the unit moves
        // of Infrastructure have a topic of their own, declared by Parties.
        var foreign = Declared
            .SelectMany(t => t.Events.Select(e => (t.Name, e.Type)))
            .Where(x => x.Type.Assembly != Solution.Infrastructure)
            .GroupBy(x => x.Name)
            .Where(g => g.Select(x => x.Type.Assembly).Distinct().Count() > 1)
            .Select(g => g.Key)
            .ToList();

        Assert.True(foreign.Count == 0, $"A topic carries the events of one module: {string.Join(", ", foreign)}.");
    }

    [Fact]
    public void Topics_are_named_leasecore_name_events_and_have_partitions()
    {
        Assert.All(Declared, t =>
        {
            Assert.Matches(@"^leasecore\.[a-z-]+\.events$", t.Name);
            Assert.InRange(t.Partitions, 1, 12);
            Assert.NotEmpty(t.Events);
        });
    }

    [Fact]
    public void Every_event_has_a_key_that_is_not_empty()
    {
        foreach (var @event in Declared.SelectMany(t => t.Events))
        {
            var message = Sample(@event.Type)!;

            Assert.False(string.IsNullOrEmpty(@event.Key(message)), @event.Type.FullName);
        }

        // A record inside an event (the platform's TenantRecord) is built the same way: the key may be one of its fields.
        static object? Sample(Type type) =>
            type == typeof(string) ? "x"
            : type.IsEnum ? Enum.GetValues(type).GetValue(0)
            : type.IsValueType ? Activator.CreateInstance(Nullable.GetUnderlyingType(type) ?? type)
            : type.Namespace?.StartsWith("LeaseCore", StringComparison.Ordinal) == true
                ? Activator.CreateInstance(type, type.GetConstructors()[0].GetParameters().Select(p => Sample(p.ParameterType)).ToArray())
                : null;
    }

    [Fact]
    public void Contracts_do_not_know_about_kafka()
    {
        var result = NetArchTest.Rules.Types.InAssemblies(Solution.Contracts)
            .ShouldNot()
            .HaveDependencyOnAny("Confluent.Kafka", "Wolverine.Kafka", "LeaseCore.Infrastructure.Messaging")
            .GetResult();

        Assert.True(result.IsSuccessful, string.Join(", ", result.FailingTypeNames ?? []));
    }

    [Fact]
    public void Settings_replicate_to_the_given_number_of_brokers_and_require_all_but_one_in_sync()
    {
        var topic = Declared[0];

        var single = topic.SettingsFor(1);
        var cluster = topic.SettingsFor(3);

        Assert.Equal((1, "1"), (single.ReplicationFactor, single.Config["min.insync.replicas"]));
        Assert.Equal((3, "2"), (cluster.ReplicationFactor, cluster.Config["min.insync.replicas"]));
        Assert.Equal("false", cluster.Config["unclean.leader.election.enable"]);
    }
}
