using Confluent.Kafka;
using Confluent.Kafka.Admin;
using Microsoft.Extensions.Logging;

namespace LeaseCore.Infrastructure.Messaging;

/// <summary>
/// Creates the topics the modules declared and sets their configuration, the only thing in the system that does:
/// Wolverine runs without <c>AutoProvision</c> and the brokers without <c>auto.create.topics.enable</c>. Run as the
/// API's <c>kafka-topics</c> command (AppHost does it before the API starts; an operator can on a real cluster) and by the
/// integration tests. Safe to repeat: an existing topic keeps its partitions (they can be raised by hand, never lowered) and
/// gets the configuration of the declaration.
/// </summary>
public sealed partial class KafkaTopicsProvisioner(KafkaSettings settings, IntegrationTopicRegistry registry, ILogger<KafkaTopicsProvisioner> logger)
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan GiveUpAfter = TimeSpan.FromMinutes(2);

    public async Task EnsureAsync(CancellationToken ct)
    {
        var config = new AdminClientConfig { BootstrapServers = settings.BootstrapServers };
        KafkaWiring.Apply(settings, config);
        using var admin = new AdminClientBuilder(config).Build();
        var topics = registry.Topics.Select(t => t.SettingsFor(settings.ReplicationFactor)).ToList();

        // Brokers that have just started may not have elected a controller or may not all have joined yet (replication
        // factor 3 needs three of them), so creating is retried until they have.
        var deadline = DateTime.UtcNow + GiveUpAfter;
        while (true)
        {
            try
            {
                await CreateAsync(admin, topics);
                break;
            }
            catch (Exception e) when (e is CreateTopicsException or KafkaException && DateTime.UtcNow < deadline)
            {
                LogRetry(logger, e.Message);
                await Task.Delay(TimeSpan.FromSeconds(2), ct);
            }
        }

        await admin.IncrementalAlterConfigsAsync(
            topics.ToDictionary(
                t => new ConfigResource { Type = ResourceType.Topic, Name = t.Name },
                t => t.Config.Select(c => new ConfigEntry { Name = c.Key, Value = c.Value, IncrementalOperation = AlterConfigOpType.Set }).ToList()),
            new IncrementalAlterConfigsOptions { RequestTimeout = Timeout });

        var metadata = admin.GetMetadata(Timeout);
        foreach (var topic in topics)
        {
            var actual = metadata.Topics.Single(t => t.Topic == topic.Name).Partitions.Count;
            LogTopic(logger, topic.Name, actual, topic.ReplicationFactor);
            if (actual < topic.Partitions)
            {
                LogFewerPartitions(logger, topic.Name, actual, topic.Partitions);
            }
        }
    }

    private static async Task CreateAsync(IAdminClient admin, List<TopicSettings> topics)
    {
        try
        {
            await admin.CreateTopicsAsync(
                topics.Select(t => new TopicSpecification { Name = t.Name, NumPartitions = t.Partitions, ReplicationFactor = (short)t.ReplicationFactor, Configs = t.Config.ToDictionary() }),
                new CreateTopicsOptions { RequestTimeout = Timeout });
        }
        catch (CreateTopicsException e) when (e.Results.All(r => r.Error.Code is ErrorCode.NoError or ErrorCode.TopicAlreadyExists))
        {
            // Created before: that is the point of running this again.
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Kafka brokers are not ready for the topics yet: {Reason}")]
    private static partial void LogRetry(ILogger logger, string reason);

    [LoggerMessage(Level = LogLevel.Information, Message = "Kafka topic {Topic}: {Partitions} partitions, replication factor {ReplicationFactor}")]
    private static partial void LogTopic(ILogger logger, string topic, int partitions, int replicationFactor);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Kafka topic {Topic} has {Actual} partitions, the declaration says {Expected}; raise them by hand")]
    private static partial void LogFewerPartitions(ILogger logger, string topic, int actual, int expected);
}
