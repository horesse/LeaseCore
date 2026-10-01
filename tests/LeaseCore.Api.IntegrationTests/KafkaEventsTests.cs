using System.Text;
using System.Text.Json.Nodes;
using Confluent.Kafka;
using Confluent.Kafka.Admin;
using LeaseCore.Api;
using LeaseCore.Infrastructure.Messaging;
using LeaseCore.Reference.Endpoints;

namespace LeaseCore.Api.IntegrationTests;

/// <summary>Integration events go through Kafka (docs/kafka.md): where they land, what the message looks like, and which topics the API creates at start.</summary>
public sealed class KafkaEventsTests(ApiFixture api)
{
    [Fact]
    public async Task Event_lands_on_its_topic_keyed_by_the_aggregate_with_its_type_in_a_header()
    {
        using var admin = await api.CreateClientAsync("hq.admin");
        var code = "kfk-" + TestJson.Unique(6);
        (await admin.PostJson("/api/rate-indexes", new CreateRateIndexRequest(code, "Kafka"))).EnsureSuccessStatusCode();
        using var consumer = Consume(IntegrationTopic.NameFor("reference"));

        (await admin.PutJson($"/api/rate-indexes/{code}/values", new SetRateIndexValueRequest(new DateOnly(2021, 1, 1), 7.5m))).EnsureSuccessStatusCode();
        var message = Read(consumer, m => m.Message.Key == code);

        Assert.Equal(code, message.Message.Key);
        Assert.Equal("LeaseCore.Reference.Contracts.RateIndexValueSet", Encoding.UTF8.GetString(message.Message.Headers.GetLastBytes("message-type")));
        var body = JsonNode.Parse(message.Message.Value)!;
        Assert.Equal((code, 7.5m), ((string?)body["indexCode"], (decimal?)body["value"]));
    }

    [Fact]
    public async Task Every_declared_topic_exists_with_its_partitions_and_unknown_topics_are_not_created_on_demand()
    {
        using var admin = new AdminClientBuilder(new AdminClientConfig { BootstrapServers = api.KafkaBootstrapServers }).Build();
        var unknown = "leasecore.nobody-created-this.events";

        var metadata = admin.GetMetadata(TimeSpan.FromSeconds(10));
        _ = admin.GetMetadata(unknown, TimeSpan.FromSeconds(10));
        var after = admin.GetMetadata(TimeSpan.FromSeconds(10));

        Assert.All(Modules.DeclaredTopics().Topics, t =>
            Assert.Equal(t.Partitions, metadata.Topics.Single(x => x.Topic == t.Name).Partitions.Count));
        Assert.DoesNotContain(after.Topics, t => t.Topic == unknown);
    }

    [Fact]
    public async Task Topics_are_created_with_the_declared_settings()
    {
        using var admin = new AdminClientBuilder(new AdminClientConfig { BootstrapServers = api.KafkaBootstrapServers }).Build();
        var topic = Modules.DeclaredTopics().Topics.Single(t => t.Name == IntegrationTopic.NameFor("contracts"));
        var expected = topic.SettingsFor(replicationFactor: 1);

        var config = (await admin.DescribeConfigsAsync([new ConfigResource { Type = ResourceType.Topic, Name = topic.Name }])).Single().Entries;

        Assert.All(expected.Config, c => Assert.Equal(c.Value, config[c.Key].Value));
    }

    private IConsumer<string, string> Consume(string topic)
    {
        var consumer = new ConsumerBuilder<string, string>(new ConsumerConfig
        {
            BootstrapServers = api.KafkaBootstrapServers,
            GroupId = "test-" + Guid.NewGuid().ToString("N"),
            AutoOffsetReset = AutoOffsetReset.Earliest,
            EnableAutoCommit = false,
        }).Build();
        consumer.Subscribe(topic);
        return consumer;
    }

    private static ConsumeResult<string, string> Read(IConsumer<string, string> consumer, Func<ConsumeResult<string, string>, bool> match)
    {
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (DateTime.UtcNow < deadline)
        {
            if (consumer.Consume(TimeSpan.FromSeconds(1)) is { } result && match(result))
            {
                return result;
            }
        }

        throw new TimeoutException("The event did not reach the topic.");
    }
}
