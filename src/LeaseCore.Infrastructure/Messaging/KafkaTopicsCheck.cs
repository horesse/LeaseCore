using Confluent.Kafka;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace LeaseCore.Infrastructure.Messaging;

/// <summary>
/// Wolverine does not create topics here (no <c>AutoProvision</c>), so a missing one would only show up as a listener that
/// hears nothing and a producer that keeps retrying. This stops the application at start instead, naming the topics, and
/// warns when a topic has fewer partitions than the declaration says (they can be raised, never lowered).
/// </summary>
public sealed partial class KafkaTopicsCheck(KafkaSettings settings, IntegrationTopicRegistry registry, ILogger<KafkaTopicsCheck> logger) : IHostedService
{
    private static readonly TimeSpan MetadataTimeout = TimeSpan.FromSeconds(15);

    public Task StartAsync(CancellationToken cancellationToken)
    {
        var config = new AdminClientConfig { BootstrapServers = settings.BootstrapServers };
        KafkaWiring.Apply(settings, config);
        using var admin = new AdminClientBuilder(config).Build();

        Metadata metadata;
        try
        {
            metadata = admin.GetMetadata(MetadataTimeout);
        }
        catch (KafkaException e)
        {
            throw new InvalidOperationException($"Kafka at {settings.BootstrapServers} did not answer: {e.Message}", e);
        }

        var missing = new List<string>();
        foreach (var topic in registry.Topics)
        {
            var found = metadata.Topics.FirstOrDefault(t => t.Topic == topic.Name && t.Error.Code == ErrorCode.NoError);
            if (found is null)
            {
                missing.Add(topic.Name);
            }
            else if (found.Partitions.Count < topic.Partitions)
            {
                LogFewerPartitions(logger, topic.Name, found.Partitions.Count, topic.Partitions);
            }
        }

        if (missing.Count > 0)
        {
            throw new InvalidOperationException(
                $"Kafka topics are missing: {string.Join(", ", missing)}. The application does not create topics; create them first "
                + "(AppHost does it in the kafka-topics job, otherwise run the API with the argument kafka-topics, see docs/kafka.md).");
        }

        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    [LoggerMessage(Level = LogLevel.Warning, Message = "Kafka topic {Topic} has {Actual} partitions, the module declares {Expected}; raise them by hand")]
    private static partial void LogFewerPartitions(ILogger logger, string topic, int actual, int expected);
}
