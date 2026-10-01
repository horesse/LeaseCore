using System.Globalization;
using System.Text;

namespace LeaseCore.Messaging;

/// <summary>
/// The bash script that creates every topic of <see cref="IntegrationTopics"/> with the Kafka command line tools of the
/// <c>apache/kafka</c> image. AppHost runs it as the <c>kafka-topics</c> job and the integration tests run it in their
/// broker, so topics come from the same catalog and the same commands everywhere. An operator can run it on a real cluster
/// the same way. Safe to repeat.
/// </summary>
public static class TopicsScript
{
    /// <summary>
    /// Creates every topic and sets its configuration. The brokers need a moment to elect their controller, so each command is
    /// retried. An existing topic keeps its partitions (they can be raised by hand, never lowered) and gets the catalog's configuration.
    /// </summary>
    /// <param name="bootstrapServers">The brokers as seen from where the script runs.</param>
    /// <param name="brokers">Brokers in the cluster: sets the replication factor and <c>min.insync.replicas</c> (<see cref="IntegrationTopic.SettingsFor"/>).</param>
    public static string Create(string bootstrapServers, int brokers)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(bootstrapServers);
        var script = new StringBuilder();
        script.AppendLine("set -u");
        script.AppendLine(CultureInfo.InvariantCulture, $"BS={bootstrapServers}");
        script.AppendLine("T=/opt/kafka/bin/kafka-topics.sh");
        script.AppendLine("C=/opt/kafka/bin/kafka-configs.sh");
        script.AppendLine("retry() { for i in $(seq 1 60); do \"$@\" && return 0; echo \"retrying ($i)\"; sleep 2; done; return 1; }");
        foreach (var topic in IntegrationTopics.All.Select(t => t.SettingsFor(brokers)))
        {
            var config = string.Join(',', topic.Config.OrderBy(c => c.Key, StringComparer.Ordinal).Select(c => $"{c.Key}={c.Value}"));
            script.AppendLine(CultureInfo.InvariantCulture, $"retry $T --bootstrap-server $BS --create --if-not-exists --topic {topic.Name} --partitions {topic.Partitions} --replication-factor {topic.ReplicationFactor} || exit 1");
            script.AppendLine(CultureInfo.InvariantCulture, $"retry $C --bootstrap-server $BS --entity-type topics --entity-name {topic.Name} --alter --add-config {config} || exit 1");
        }

        script.AppendLine("$T --bootstrap-server $BS --describe");
        return script.ToString();
    }
}
