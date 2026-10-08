using System.Globalization;
using LeaseCore.SharedKernel.Messaging;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace LeaseCore.Infrastructure.Messaging;

/// <summary>
/// An integration event on a Kafka topic. <paramref name="Key"/> is the Kafka message key: events with the same key land
/// in the same partition and are read in the order they were written, so the key is the aggregate the event is about.
/// </summary>
/// <param name="Type">The event record. The wire name (header <c>message-type</c>) is its full CLR name.</param>
/// <param name="Key">What the event is about: <c>ContractId</c>, <c>PartyId</c>…</param>
public sealed record IntegrationEvent(Type Type, Func<object, string> Key);

/// <summary>A Kafka topic and the events it carries. A module declares its own topics (<see cref="IntegrationTopicRegistration.AddIntegrationTopic"/>).</summary>
/// <param name="Name"><c>leasecore.&lt;name&gt;.events</c>.</param>
/// <param name="Partitions">Fixed at creation. More partitions mean more consumers in parallel, but their number cannot be lowered later and the order of events with one key holds only inside one partition.</param>
/// <param name="Publish">This application sends the topic's events.</param>
/// <param name="Listen">This application handles the topic's events.</param>
/// <param name="Broadcast">Every process of the application reads every event, from the moment it starts, without the inbox: for state each process keeps in memory (the platform's catalog).</param>
public sealed record IntegrationTopic(string Name, int Partitions, IReadOnlyList<IntegrationEvent> Events, bool Publish = true, bool Listen = true, bool Broadcast = false)
{
    /// <summary>How long events stay in the topic. The source of truth is the module's PostgreSQL schema, so a week is a replay window, not a store.</summary>
    public static readonly TimeSpan Retention = TimeSpan.FromDays(7);

    public static string NameFor(string name) => $"leasecore.{name}.events";

    /// <summary>
    /// Topic settings for <paramref name="replicationFactor"/> replicas of every partition: a write is acknowledged only when
    /// all but one of them are in sync (<c>min.insync.replicas</c>), so one broker can be down without losing an event or stopping writes.
    /// </summary>
    public TopicSettings SettingsFor(int replicationFactor)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(replicationFactor, 1);
        return new TopicSettings(
            Name,
            Partitions,
            replicationFactor,
            new Dictionary<string, string>
            {
                ["min.insync.replicas"] = Math.Max(1, replicationFactor - 1).ToString(CultureInfo.InvariantCulture),
                ["retention.ms"] = ((long)Retention.TotalMilliseconds).ToString(CultureInfo.InvariantCulture),
                ["cleanup.policy"] = "delete",
                ["unclean.leader.election.enable"] = "false",
            });
    }
}

/// <summary>What creating a topic needs.</summary>
public sealed record TopicSettings(string Name, int Partitions, int ReplicationFactor, IReadOnlyDictionary<string, string> Config);

/// <summary>Lists the events of one topic while a module declares it.</summary>
public sealed class IntegrationTopicBuilder
{
    private readonly List<IntegrationEvent> _events = [];

    internal IReadOnlyList<IntegrationEvent> Events => _events;

    /// <summary>An event keyed by a numeric id of the aggregate it is about.</summary>
    public IntegrationTopicBuilder Event<T>(Func<T, long> key)
        where T : IIntegrationEvent
    {
        ArgumentNullException.ThrowIfNull(key);
        return Add(new IntegrationEvent(typeof(T), e => key((T)e).ToString(CultureInfo.InvariantCulture)));
    }

    /// <summary>An event keyed by a code of the aggregate it is about (a currency, an index), or by a constant when all events must stay in one order.</summary>
    public IntegrationTopicBuilder Event<T>(Func<T, string> key)
        where T : IIntegrationEvent
    {
        ArgumentNullException.ThrowIfNull(key);
        return Add(new IntegrationEvent(typeof(T), e => key((T)e)));
    }

    private IntegrationTopicBuilder Add(IntegrationEvent @event)
    {
        _events.Add(@event);
        return this;
    }
}

/// <summary>
/// Every topic the modules declared. The host reads it to route events and to create the topics at start, and an architecture test to check that no event is left without one.
/// </summary>
public sealed class IntegrationTopicRegistry
{
    private readonly List<IntegrationTopic> _topics = [];

    public IReadOnlyList<IntegrationTopic> Topics => _topics;

    internal void Add(IntegrationTopic topic)
    {
        if (_topics.Any(t => t.Name == topic.Name))
        {
            throw new InvalidOperationException($"Kafka topic {topic.Name} is declared twice.");
        }

        var taken = topic.Events.Select(e => e.Type).Intersect(_topics.SelectMany(t => t.Events).Select(e => e.Type)).FirstOrDefault();
        if (taken is not null)
        {
            throw new InvalidOperationException($"{taken.FullName} is already on another topic: an event has exactly one.");
        }

        _topics.Add(topic);
    }
}

public static class IntegrationTopicRegistration
{
    /// <summary>
    /// A module declares a topic of its integration events: <c>leasecore.&lt;name&gt;.events</c> with its partitions, the
    /// events on it and the key of each (the aggregate it is about, see <see cref="IntegrationEvent"/>). The host publishes and
    /// listens exactly on the declared topics; docs/kafka.md describes them for consumers.
    /// </summary>
    public static IHostApplicationBuilder AddIntegrationTopic(this IHostApplicationBuilder builder, string name, int partitions, Action<IntegrationTopicBuilder> events)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(events);
        ArgumentOutOfRangeException.ThrowIfLessThan(partitions, 1);
        var topic = new IntegrationTopicBuilder();
        events(topic);
        Registry(builder.Services).Add(new IntegrationTopic(IntegrationTopic.NameFor(name), partitions, topic.Events));
        return builder;
    }

    /// <summary>
    /// A topic of events this application sends and another one handles (LeaseCore's answers to the platform): created at
    /// start like any other, not listened to.
    /// </summary>
    public static IHostApplicationBuilder AddOutgoingIntegrationTopic(this IHostApplicationBuilder builder, string name, int partitions, Action<IntegrationTopicBuilder> events) =>
        Add(builder, name, partitions, events, publish: true, listen: false, broadcast: false);

    /// <summary>
    /// A topic another application owns and this one handles (the platform's events in LeaseCore). With
    /// <paramref name="broadcast"/> every process reads every event from the moment it starts, in a consumer group of its
    /// own and without the inbox; otherwise one process of the application handles each event, as on its own topics.
    /// </summary>
    public static IHostApplicationBuilder AddIncomingIntegrationTopic(this IHostApplicationBuilder builder, string name, int partitions, Action<IntegrationTopicBuilder> events, bool broadcast = false) =>
        Add(builder, name, partitions, events, publish: false, listen: true, broadcast);

    private static IHostApplicationBuilder Add(IHostApplicationBuilder builder, string name, int partitions, Action<IntegrationTopicBuilder> events, bool publish, bool listen, bool broadcast)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(events);
        ArgumentOutOfRangeException.ThrowIfLessThan(partitions, 1);
        var topic = new IntegrationTopicBuilder();
        events(topic);
        Registry(builder.Services).Add(new IntegrationTopic(IntegrationTopic.NameFor(name), partitions, topic.Events, publish, listen, broadcast));
        return builder;
    }

    /// <summary>The topics declared so far; the host reads them after every module has been added.</summary>
    public static IntegrationTopicRegistry IntegrationTopics(this IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return Registry(builder.Services);
    }

    private static IntegrationTopicRegistry Registry(IServiceCollection services)
    {
        if (services.FirstOrDefault(d => d.ServiceType == typeof(IntegrationTopicRegistry))?.ImplementationInstance is IntegrationTopicRegistry existing)
        {
            return existing;
        }

        var registry = new IntegrationTopicRegistry();
        services.AddSingleton(registry);
        return registry;
    }
}
