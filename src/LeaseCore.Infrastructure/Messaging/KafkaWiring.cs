using Confluent.Kafka;
using LeaseCore.Infrastructure.Hosting;
using LeaseCore.Infrastructure.Notifications;
using Wolverine;
using Wolverine.Configuration;
using Wolverine.Kafka;

namespace LeaseCore.Infrastructure.Messaging;

/// <summary>
/// Wolverine on Kafka for the integration events of the topics the modules declare. Every setting that matters for
/// delivery is stated here, none is left to a default:
/// <list type="bullet">
/// <item>Topics are created at start by Wolverine's resource setup (<c>AddResourceSetupOnStartup</c> in the host), not by
/// <c>AutoProvision</c>, with an explicit specification from the module's declaration: partitions, replication factor
/// (<see cref="KafkaSettings.ReplicationFactor"/>) and the topic settings of <see cref="IntegrationTopic.SettingsFor"/>.
/// A topic that already exists is left as it is. The brokers never create a topic on their own.</item>
/// <item>Producer: idempotent, <c>acks=all</c>. Together with the topic's <c>min.insync.replicas</c> a written event is on
/// at least two brokers, and a retried send does not duplicate it. The send itself goes through the PostgreSQL outbox, so an
/// event is published if and only if the module's transaction committed.</item>
/// <item>Consumer: one group for the application, offsets committed by Wolverine after the message is in the PostgreSQL inbox,
/// a new group starts at the earliest offset. Events of one key (see <see cref="IntegrationEvent.Key"/>) are handled one by one in order,
/// events of different keys in parallel.</item>
/// <item>Who listens depends on the process's role (<see cref="HostRole"/>): the worker consumes the module topics, the API
/// only the broadcast ones (every process keeps the companies in memory), the migrator none; each of them publishes.</item>
/// </list>
/// Events are at least once; handlers are written for it.
/// </summary>
public static class KafkaWiring
{
    public static void UseLeaseCoreKafka(this WolverineOptions opts, KafkaSettings settings, IntegrationTopicRegistry registry, HostRole role = HostRole.All)
    {
        ArgumentNullException.ThrowIfNull(opts);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(registry);

        opts.UseKafka(settings.BootstrapServers)
            .ConfigureClient(client => Apply(settings, client))
            .UseIdempotentProducer()
            .ConfigureProducers(producer =>
            {
                producer.Acks = Acks.All;
                producer.CompressionType = CompressionType.Zstd;
                producer.LingerMs = 5;
                producer.MessageTimeoutMs = 30_000;
            })
            .ConfigureConsumers(consumer =>
            {
                consumer.GroupId = settings.ConsumerGroup;
                consumer.AutoOffsetReset = AutoOffsetReset.Earliest;
                consumer.PartitionAssignmentStrategy = PartitionAssignmentStrategy.CooperativeSticky;
                consumer.SessionTimeoutMs = 30_000;
            });

        // Events are delivered through Kafka only: the handler in this process is a consumer like any other, so the
        // same event is never handled twice (once from the local queue and once from the topic).
        opts.Policies.DisableConventionalLocalRouting();
        opts.Policies.UseDurableOutboxOnAllSendingEndpoints();

        // CMN-4: a notification to write is a command of one module's own database, not an event: it stays in process
        // (Postgres-backed local queue), outside Kafka.
        opts.PublishMessage<Notify>().ToLocalQueue("notifications");

        foreach (var topic in registry.Topics)
        {
            var listens = topic.Listen && (topic.Broadcast ? role is not HostRole.Migrator : role.ConsumesEvents());
            var settingsForTopic = topic.SettingsFor(settings.ReplicationFactor);
            void Specify(Confluent.Kafka.Admin.TopicSpecification spec)
            {
                spec.NumPartitions = settingsForTopic.Partitions;
                spec.ReplicationFactor = (short)settingsForTopic.ReplicationFactor;
                spec.Configs = settingsForTopic.Config.ToDictionary();
            }

            if (topic.Publish)
            {
                var keys = new PartitionKeyRule(topic);
                opts.Publish(rule =>
                {
                    foreach (var @event in topic.Events)
                    {
                        rule.Message(@event.Type);
                    }

                    var sender = rule.ToKafkaTopic(topic.Name)
                        .UseDurableOutbox()
                        .AddOutgoingRule(keys);

                    // Nobody in this process listens to it: the sender creates the topic.
                    if (!listens)
                    {
                        sender.Specification(Specify);
                    }
                });
            }

            if (!listens)
            {
                continue;
            }

            var listener = opts.ListenToKafkaTopic(topic.Name).Specification(Specify);
            if (topic.Broadcast)
            {
                // A consumer group of the process, from the tail, no offsets, no inbox: the process keeps what it reads in memory and reads the rest at start.
                listener.TailFromLatest().BufferedInMemory();
            }
            else
            {
                listener.ProcessConcurrentlyByKey(PartitionSlots.Five).UseDurableInbox();
            }
        }
    }

    /// <summary>The librdkafka settings every client of the application shares (producer, consumer, admin).</summary>
    public static void Apply(KafkaSettings settings, ClientConfig client)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(client);
        client.ClientId = settings.ConsumerGroup == KafkaSettings.DefaultConsumerGroup ? "leasecore-api" : settings.ConsumerGroup;
        foreach (var (key, value) in settings.Client)
        {
            client.Set(key, value);
        }
    }

}

/// <summary>Sets the Kafka message key of an outgoing event to the aggregate it is about, so the events of one aggregate share a partition and keep their order.</summary>
internal sealed class PartitionKeyRule(IntegrationTopic topic) : IEnvelopeRule
{
    private readonly Dictionary<Type, IntegrationEvent> _events = topic.Events.ToDictionary(e => e.Type);

    public void Modify(Envelope envelope)
    {
        if (envelope.Message is { } message && _events.TryGetValue(message.GetType(), out var @event))
        {
            envelope.PartitionKey = @event.Key(message);
        }
    }
}
