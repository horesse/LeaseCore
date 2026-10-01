using LeaseCore.Billing.Contracts;
using LeaseCore.Catalog.Contracts;
using LeaseCore.Contracts.Contracts;
using LeaseCore.Infrastructure.Scoping;
using LeaseCore.Origination.Contracts;
using LeaseCore.Parties.Contracts;
using LeaseCore.Products.Contracts;
using LeaseCore.Reference.Contracts;

namespace LeaseCore.Messaging;

/// <summary>
/// An integration event on a Kafka topic. <paramref name="Key"/> is the Kafka message key: events with the same key land
/// in the same partition and are read in the order they were written, so the key is the aggregate the event is about.
/// </summary>
/// <param name="Type">The event record. The wire name (header <c>message-type</c>) is its full CLR name.</param>
/// <param name="Key">What the event is about: <c>ContractId</c>, <c>PartyId</c>…</param>
public sealed record IntegrationEvent(Type Type, Func<object, string> Key)
{
    public static IntegrationEvent Of<T>(Func<T, string> key)
        where T : notnull => new(typeof(T), e => key((T)e));
}

/// <summary>A Kafka topic of one module (one topic per producing module) and the events it carries.</summary>
/// <param name="Name">Topic name: <c>leasecore.&lt;module&gt;.events</c>.</param>
/// <param name="Partitions">Fixed at creation. More partitions mean more consumers in parallel, but their number cannot be lowered later and the order of events with one key holds only inside one partition.</param>
public sealed record IntegrationTopic(string Name, int Partitions, IReadOnlyList<IntegrationEvent> Events)
{
    /// <summary>How long events stay in the topic. The source of truth is the module's PostgreSQL schema, so a week is a replay window, not a store.</summary>
    public static readonly TimeSpan Retention = TimeSpan.FromDays(7);

    /// <summary>
    /// Topic settings for a cluster of <paramref name="brokers"/> brokers: every partition on all of them
    /// (replication factor = brokers, at most 3), and a write is acknowledged only when all but one in-sync replicas have it.
    /// A single broker (tests, a laptop without the cluster) gets 1 and 1.
    /// </summary>
    public TopicSettings SettingsFor(int brokers)
    {
        var replicationFactor = Math.Clamp(brokers, 1, 3);
        return new TopicSettings(
            Name,
            Partitions,
            replicationFactor,
            new Dictionary<string, string>
            {
                ["min.insync.replicas"] = Math.Max(1, replicationFactor - 1).ToString(System.Globalization.CultureInfo.InvariantCulture),
                ["retention.ms"] = ((long)Retention.TotalMilliseconds).ToString(System.Globalization.CultureInfo.InvariantCulture),
                ["cleanup.policy"] = "delete",
                ["unclean.leader.election.enable"] = "false",
            });
    }
}

/// <summary>What <c>kafka-topics.sh --create</c> needs for a topic.</summary>
public sealed record TopicSettings(string Name, int Partitions, int ReplicationFactor, IReadOnlyDictionary<string, string> Config);

/// <summary>
/// The Kafka topology of LeaseCore, written down in one place: AppHost creates exactly these topics, the API publishes and
/// listens exactly on these, the API refuses to start when one is missing (Wolverine is not allowed to create topics), and
/// the integration tests create them the same way. docs/kafka.md describes them for consumers.
/// </summary>
public static class IntegrationTopics
{
    public const string Parties = "leasecore.parties.events";
    public const string Origination = "leasecore.origination.events";
    public const string Contracts = "leasecore.contracts.events";
    public const string Billing = "leasecore.billing.events";
    public const string Catalog = "leasecore.catalog.events";
    public const string Products = "leasecore.products.events";
    public const string Reference = "leasecore.reference.events";

    /// <summary>The org tree: ORG-11 moves are applied one at a time, in the order they were made, so all share one key.</summary>
    public const string OrgUnits = "leasecore.org-units.events";

    public static IReadOnlyList<IntegrationTopic> All { get; } =
    [
        new(Parties, 6,
        [
            IntegrationEvent.Of<PartyChanged>(e => Id(e.PartyId)),
            IntegrationEvent.Of<ClientComplianceChanged>(e => Id(e.PartyId)),
        ]),
        new(Origination, 3,
        [
            IntegrationEvent.Of<ApplicationApproved>(e => Id(e.ApplicationId)),
        ]),
        new(Contracts, 6,
        [
            IntegrationEvent.Of<ContractConcluded>(e => Id(e.ContractId)),
            IntegrationEvent.Of<ContractChanged>(e => Id(e.ContractId)),
            IntegrationEvent.Of<RevisionSigned>(e => Id(e.ContractId)),
        ]),
        new(Billing, 6,
        [
            IntegrationEvent.Of<AccountChanged>(e => Id(e.ContractId)),
        ]),
        new(Catalog, 1,
        [
            IntegrationEvent.Of<AssetSchemaPublished>(e => Id(e.AssetTypeId)),
        ]),
        new(Products, 1,
        [
            IntegrationEvent.Of<ProductVersionPublished>(e => Id(e.ProductId)),
        ]),
        new(Reference, 3,
        [
            IntegrationEvent.Of<RateImported>(e => e.CurrencyCode),
            IntegrationEvent.Of<RateIndexValueSet>(e => e.IndexCode),
        ]),
        new(OrgUnits, 1,
        [
            IntegrationEvent.Of<UnitMoved>(_ => "org-tree"),
            IntegrationEvent.Of<UnitMoveCompleted>(_ => "org-tree"),
        ]),
    ];

    private static string Id(long id) => id.ToString(System.Globalization.CultureInfo.InvariantCulture);
}
