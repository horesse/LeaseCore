using System.Globalization;
using Confluent.Kafka;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
/// <summary>
/// Kafka for the integration events: a KRaft cluster of three brokers (Apache Kafka, no ZooKeeper), every broker also a controller.
/// With replication factor 3 and <c>min.insync.replicas=2</c> any one broker can be down without losing an event or stopping
/// writes. Brokers never create a topic on their own (<c>auto.create.topics.enable</c> is off): the API creates the topics
/// the modules declared at start, with replication factor 3, so a broker counts as healthy only once all three are in the
/// cluster, and the API waits for every one of them.
/// </summary>
internal static class KafkaCluster
{
    public const int Brokers = 3;

    /// <summary>Replicas of every partition: all brokers (<c>Kafka:ReplicationFactor</c> of the API).</summary>
    public const int ReplicationFactor = Brokers;

    private const string Image = "apache/kafka";
    private const string Tag = "4.3.1";

    // A fixed cluster id (a base64 UUID): the data volumes belong to this cluster, a broker with another id refuses to start on them.
    private const string ClusterId = "tlcy7wFfQJOeCfN4kqU6xA";

    private const int InternalPort = 9092;
    private const int ControllerPort = 9093;
    private const int FirstHostPort = 29092;

    // Aspire publishes a container port on IPv4 loopback only (127.0.0.1:29092->29092). "localhost" resolves to ::1 first on
    // Windows, so a client given "localhost" dials a closed IPv6 port and waits about two seconds on every connection before
    // it falls back; the health check below then times out and the API never starts. Brokers advertise, and clients dial, the
    // IPv4 address itself.
    private const string HostAddress = "127.0.0.1";

    /// <summary>Brokers as the application on the host sees them (listener <c>EXTERNAL</c>): fixed ports, because the address a broker advertises must be the one the client dials.</summary>
    public static string HostBootstrapServers { get; } = string.Join(',', Enumerable.Range(0, Brokers).Select(i => $"{HostAddress}:{FirstHostPort + i}"));

    /// <summary>Brokers as the containers of the network see them (listener <c>INTERNAL</c>).</summary>
    private static string NetworkBootstrapServers { get; } = string.Join(',', Enumerable.Range(1, Brokers).Select(i => $"kafka-{i}:{InternalPort}"));

    public static IReadOnlyList<IResourceBuilder<ContainerResource>> AddKafkaCluster(this IDistributedApplicationBuilder builder)
    {
        var voters = string.Join(',', Enumerable.Range(1, Brokers).Select(i => $"{i}@kafka-{i}:{ControllerPort}"));
        var brokers = new List<IResourceBuilder<ContainerResource>>();
        for (var id = 1; id <= Brokers; id++)
        {
            var hostPort = FirstHostPort + id - 1;
            var listeners = string.Create(CultureInfo.InvariantCulture, $"INTERNAL://:{InternalPort},CONTROLLER://:{ControllerPort},EXTERNAL://:{hostPort}");
            var advertised = string.Create(CultureInfo.InvariantCulture, $"INTERNAL://kafka-{id}:{InternalPort},EXTERNAL://{HostAddress}:{hostPort}");
            var healthCheck = $"kafka-{id}-in-cluster";
            builder.Services.AddHealthChecks().AddCheck(healthCheck, new BrokerInClusterCheck($"{HostAddress}:{hostPort}"));
            brokers.Add(builder.AddContainer($"kafka-{id}", Image, Tag)
                .WithHealthCheck(healthCheck)
                .WithVolume($"leasecore-kafka-{id}", "/var/lib/kafka/data")
                .WithEndpoint(port: hostPort, targetPort: hostPort, scheme: "tcp", name: "external", isProxied: false)
                .WithEnvironment("CLUSTER_ID", ClusterId)
                .WithEnvironment("KAFKA_NODE_ID", id.ToString(CultureInfo.InvariantCulture))
                .WithEnvironment("KAFKA_PROCESS_ROLES", "broker,controller")
                .WithEnvironment("KAFKA_CONTROLLER_QUORUM_VOTERS", voters)
                .WithEnvironment("KAFKA_CONTROLLER_LISTENER_NAMES", "CONTROLLER")
                .WithEnvironment("KAFKA_LISTENERS", listeners)
                .WithEnvironment("KAFKA_ADVERTISED_LISTENERS", advertised)
                .WithEnvironment("KAFKA_LISTENER_SECURITY_PROTOCOL_MAP", "INTERNAL:PLAINTEXT,CONTROLLER:PLAINTEXT,EXTERNAL:PLAINTEXT")
                .WithEnvironment("KAFKA_INTER_BROKER_LISTENER_NAME", "INTERNAL")

                // Nothing appears by itself: a topic no module declared does not exist.
                .WithEnvironment("KAFKA_AUTO_CREATE_TOPICS_ENABLE", "false")
                .WithEnvironment("KAFKA_DELETE_TOPIC_ENABLE", "true")
                .WithEnvironment("KAFKA_UNCLEAN_LEADER_ELECTION_ENABLE", "false")
                .WithEnvironment("KAFKA_DEFAULT_REPLICATION_FACTOR", Brokers.ToString(CultureInfo.InvariantCulture))
                .WithEnvironment("KAFKA_MIN_INSYNC_REPLICAS", "2")
                .WithEnvironment("KAFKA_OFFSETS_TOPIC_REPLICATION_FACTOR", Brokers.ToString(CultureInfo.InvariantCulture))
                .WithEnvironment("KAFKA_TRANSACTION_STATE_LOG_REPLICATION_FACTOR", Brokers.ToString(CultureInfo.InvariantCulture))
                .WithEnvironment("KAFKA_TRANSACTION_STATE_LOG_MIN_ISR", "2")
                .WithEnvironment("KAFKA_GROUP_INITIAL_REBALANCE_DELAY_MS", "0")
                .WithEnvironment("KAFKA_HEAP_OPTS", "-Xms512m -Xmx512m"));
        }

        // Read-only look at topics, partitions and consumer groups in the dashboard.
        builder.AddContainer("kafka-ui", "ghcr.io/kafbat/kafka-ui", "v1.4.2")
            .WithHttpEndpoint(targetPort: 8080, name: "http")
            .WithEnvironment("KAFKA_CLUSTERS_0_NAME", "leasecore")
            .WithEnvironment("KAFKA_CLUSTERS_0_BOOTSTRAPSERVERS", NetworkBootstrapServers)
            .WithEnvironment("KAFKA_CLUSTERS_0_READONLY", "true")
            .WaitFor(brokers[0]);

        return brokers;
    }

    /// <summary>
    /// Healthy when the broker answers and sees all <see cref="Brokers"/> brokers in the cluster: creating a topic with
    /// replication factor 3 fails while one of them is still joining.
    /// </summary>
    private sealed class BrokerInClusterCheck(string bootstrapServers) : IHealthCheck
    {
        public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default) => Task.Run(() =>
        {
            try
            {
                // While the brokers start every check fails; the reason goes into the result shown in the dashboard, not as
                // librdkafka lines on the AppHost console.
                using var admin = new AdminClientBuilder(new AdminClientConfig { BootstrapServers = bootstrapServers, SocketTimeoutMs = 5_000 })
                    .SetLogHandler((_, _) => { })
                    .SetErrorHandler((_, _) => { })
                    .Build();
                var joined = admin.GetMetadata(TimeSpan.FromSeconds(5)).Brokers.Count;
                return joined >= Brokers
                    ? HealthCheckResult.Healthy()
                    : HealthCheckResult.Unhealthy($"{joined} of {Brokers} brokers in the cluster");
            }
            catch (KafkaException e)
            {
                return HealthCheckResult.Unhealthy(e.Message);
            }
        }, cancellationToken);
    }
}
