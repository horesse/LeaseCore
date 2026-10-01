using Microsoft.Extensions.Configuration;

namespace LeaseCore.Infrastructure.Messaging;

/// <summary>
/// How the application reaches Kafka. <c>ConnectionStrings:kafka</c> is the bootstrap list (Aspire passes it; a real stand
/// sets it by hand), everything else is under <c>Kafka</c>:
/// <c>Kafka:ConsumerGroup</c>, <c>Kafka:ReplicationFactor</c> (replicas of every partition when the application creates a topic at start,
/// 3 by default; a single-broker stand sets 1) and <c>Kafka:Client:&lt;librdkafka setting&gt;</c> for security (<c>security.protocol</c>,
/// <c>sasl.mechanism</c>…), TLS and the like.
/// </summary>
public sealed record KafkaSettings(string BootstrapServers, string ConsumerGroup, int ReplicationFactor, IReadOnlyDictionary<string, string> Client)
{
    public const string ConnectionName = "kafka";
    public const string DefaultConsumerGroup = "leasecore";
    public const int DefaultReplicationFactor = 3;

    public static KafkaSettings From(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var bootstrap = configuration.GetConnectionString(ConnectionName);
        if (string.IsNullOrWhiteSpace(bootstrap))
        {
            throw new InvalidOperationException(
                $"Kafka is not configured: set the connection string '{ConnectionName}' to the bootstrap servers (host:port,host:port). Integration events between modules have no other transport.");
        }

        var client = configuration.GetSection("Kafka:Client").GetChildren()
            .Where(c => c.Value is not null)
            .ToDictionary(c => c.Key, c => c.Value!);
        return new KafkaSettings(
            bootstrap,
            configuration["Kafka:ConsumerGroup"] ?? DefaultConsumerGroup,
            configuration.GetValue("Kafka:ReplicationFactor", DefaultReplicationFactor),
            client);
    }
}
