using System.Text;
using System.Text.Json.Nodes;
using Confluent.Kafka;
using Confluent.Kafka.Admin;
using LeaseCore.Api;
using LeaseCore.Contracts.Contracts;
using LeaseCore.Infrastructure.Messaging;
using LeaseCore.Reference.Endpoints;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;

namespace LeaseCore.Api.IntegrationTests;

/// <summary>Integration events go through Kafka (docs/kafka.md): where they land, what the message looks like, and that topics are only ever created outside the application.</summary>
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
    public async Task Start_fails_naming_the_topic_when_one_is_missing()
    {
        var builder = Host.CreateApplicationBuilder();
        builder.AddIntegrationTopic("contracts", 6, topic => topic.Event<ContractChanged>(e => e.ContractId))
            .AddIntegrationTopic("missing", 1, topic => topic.Event<ContractConcluded>(e => e.ContractId));
        var check = new KafkaTopicsCheck(Settings(), builder.IntegrationTopics(), NullLogger<KafkaTopicsCheck>.Instance);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => check.StartAsync(TestContext.Current.CancellationToken));

        Assert.Contains("leasecore.missing.events", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("leasecore.contracts.events", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Start_passes_when_every_topic_exists()
    {
        var check = new KafkaTopicsCheck(Settings(), Modules.DeclaredTopics(), NullLogger<KafkaTopicsCheck>.Instance);

        await check.StartAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Provisioning_again_changes_nothing_and_resets_the_configuration_of_a_topic()
    {
        using var admin = new AdminClientBuilder(new AdminClientConfig { BootstrapServers = api.KafkaBootstrapServers }).Build();
        var topic = IntegrationTopic.NameFor("billing");
        var resource = new ConfigResource { Type = ResourceType.Topic, Name = topic };
        await admin.IncrementalAlterConfigsAsync(new Dictionary<ConfigResource, List<ConfigEntry>>
        {
            [resource] = [new ConfigEntry { Name = "retention.ms", Value = "1000", IncrementalOperation = AlterConfigOpType.Set }],
        });

        await new KafkaTopicsProvisioner(Settings(), Modules.DeclaredTopics(), NullLogger<KafkaTopicsProvisioner>.Instance).EnsureAsync(TestContext.Current.CancellationToken);

        var config = (await admin.DescribeConfigsAsync([resource])).Single().Entries;
        Assert.Equal(((long)IntegrationTopic.Retention.TotalMilliseconds).ToString(System.Globalization.CultureInfo.InvariantCulture), config["retention.ms"].Value);
    }

    private KafkaSettings Settings() => new(api.KafkaBootstrapServers, "check", 1, new Dictionary<string, string>());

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
