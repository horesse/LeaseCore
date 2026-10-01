using Confluent.Kafka;
using LeaseCore.Infrastructure.Notifications;
using Microsoft.Extensions.DependencyInjection;
using Wolverine;
using Wolverine.Configuration;
using Wolverine.Kafka;

namespace LeaseCore.Infrastructure.Messaging;

/// <summary>
/// Wolverine on Kafka for the integration events of the topics the modules declare. Every setting that matters for
/// delivery is stated here, none is left to a default:
/// <list type="bullet">
/// <item>No <c>AutoProvision</c>: Wolverine neither creates nor changes topics. They exist before the application starts
/// (<see cref="KafkaTopicsProvisioner"/>: AppHost's <c>kafka-topics</c> job, an operator, the test fixture) and <see cref="KafkaTopicsCheck"/> stops the
/// application when one is missing.</item>
/// <item>Producer: idempotent, <c>acks=all</c>. Together with the topic's <c>min.insync.replicas</c> a written event is on
/// at least two brokers, and a retried send does not duplicate it. The send itself goes through the PostgreSQL outbox, so an
/// event is published if and only if the module's transaction committed.</item>
/// <item>Consumer: one group for the application, offsets committed by Wolverine after the message is in the PostgreSQL inbox,
/// a new group starts at the earliest offset. Events of one key (see <see cref="IntegrationEvent.Key"/>) are handled one by one in order,
/// events of different keys in parallel.</item>
/// </list>
/// Events are at least once; handlers are written for it.
/// </summary>
public static class KafkaWiring
{
    public static void UseLeaseCoreKafka(this WolverineOptions opts, KafkaSettings settings, IntegrationTopicRegistry registry)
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
            var keys = new PartitionKeyRule(topic);
            opts.Publish(rule =>
            {
                foreach (var @event in topic.Events)
                {
                    rule.Message(@event.Type);
                }

                rule.ToKafkaTopic(topic.Name)
                    .UseDurableOutbox()
                    .AddOutgoingRule(keys)
                    .ExternallyOwned();
            });

            opts.ListenToKafkaTopic(topic.Name)
                .ProcessConcurrentlyByKey(PartitionSlots.Five)
                .UseDurableInbox()
                .ExternallyOwned();
        }
    }

    /// <summary>The librdkafka settings every client of the application shares (producer, consumer, admin).</summary>
    public static void Apply(KafkaSettings settings, ClientConfig client)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(client);
        client.ClientId = "leasecore-api";
        foreach (var (key, value) in settings.Client)
        {
            client.Set(key, value);
        }
    }

    /// <summary>Registers <see cref="KafkaTopicsCheck"/>; call before <c>UseWolverine</c> so it runs before the listeners start.</summary>
    public static IServiceCollection AddKafkaTopicsCheck(this IServiceCollection services, KafkaSettings settings) =>
        services.AddSingleton<Microsoft.Extensions.Hosting.IHostedService>(sp => new KafkaTopicsCheck(
            settings, sp.GetRequiredService<IntegrationTopicRegistry>(), sp.GetRequiredService<Microsoft.Extensions.Logging.ILogger<KafkaTopicsCheck>>()));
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
