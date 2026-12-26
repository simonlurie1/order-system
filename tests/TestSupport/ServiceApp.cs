using System.Text.Json;
using BuildingBlocks;
using Confluent.Kafka;
using Confluent.Kafka.Admin;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.Kafka;
using Testcontainers.PostgreSql;
using Xunit;

namespace TestSupport;

/// <summary>One real service with a real PostgreSQL and a real Kafka.</summary>
public class ServiceApp<TProgram, TContext> : WebApplicationFactory<TProgram>, IAsyncLifetime
    where TProgram : class
    where TContext : DbContext
{
    private static readonly string[] MainTopics =
        [Topics.OrderPlaced, Topics.InventoryReserved, Topics.InventoryRejected, Topics.DeliveryStarted];

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:18.7-alpine").Build();
    private readonly KafkaContainer _kafka = new KafkaBuilder("apache/kafka:4.3.2").Build();
    private readonly TestTokens _tokens = new();

    public async ValueTask InitializeAsync()
    {
        await Task.WhenAll(_postgres.StartAsync(), _kafka.StartAsync());
        using var admin = new AdminClientBuilder(
            new AdminClientConfig { BootstrapServers = _kafka.GetBootstrapAddress() }).Build();
        await admin.CreateTopicsAsync(MainTopics
            .SelectMany(topic => new[] { topic, topic + Topics.DeadLetterSuffix })
            .Select(topic => new TopicSpecification { Name = topic, NumPartitions = 1, ReplicationFactor = 1 }));
        _ = Server; // Starts the service.
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("ConnectionStrings:Database", _postgres.GetConnectionString());
        builder.UseSetting("Kafka:BootstrapServers", _kafka.GetBootstrapAddress());
        builder.UseSetting("Auth:JwksUrl", "http://not-used");
        builder.ConfigureTestServices(_tokens.Trust);
    }

    public HttpClient CreateClientFor(Guid userId) => _tokens.SignIn(CreateClient(), userId);

    public static EventEnvelope<TPayload> NewEvent<TPayload>(string topic, TPayload payload) =>
        new(Guid.NewGuid(), topic, DateTimeOffset.UtcNow, Guid.NewGuid().ToString(), payload);

    public Task SendAsync<TPayload>(Guid orderId, EventEnvelope<TPayload> message) =>
        SendAsync(message.EventType, orderId.ToString(), JsonSerializer.Serialize(message, JsonSerializerOptions.Web));

    public async Task SendAsync(string topic, string key, string content)
    {
        using var producer = new ProducerBuilder<string, string>(
            new ProducerConfig { BootstrapServers = _kafka.GetBootstrapAddress() }).Build();
        await producer.ProduceAsync(topic, new Message<string, string> { Key = key, Value = content });
    }

    /// <summary>Reads a topic from its start until a message with this key arrives.</summary>
    public async Task<string> WaitForMessageAsync(string topic, string key, CancellationToken cancel)
    {
        using var consumer = new ConsumerBuilder<string, string>(new ConsumerConfig
        {
            BootstrapServers = _kafka.GetBootstrapAddress(), GroupId = Guid.NewGuid().ToString()
        }).Build();
        consumer.Assign(new TopicPartitionOffset(topic, 0, Offset.Beginning));

        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (DateTime.UtcNow < deadline)
        {
            var result = await Task.Run(() => consumer.Consume(TimeSpan.FromMilliseconds(500)), cancel);
            if (result?.Message.Key == key)
                return result.Message.Value;
        }
        throw new TimeoutException($"No message with key {key} arrived on {topic}.");
    }

    /// <summary>Handles an event directly, without Kafka in the middle.</summary>
    public async Task ProcessAsync<TPayload>(EventEnvelope<TPayload> message, CancellationToken cancel)
    {
        await using var scope = Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<EventProcessor<TContext, TPayload>>()
            .ProcessAsync(message, cancel);
    }

    public async Task<T> QueryAsync<T>(Func<TContext, Task<T>> query)
    {
        await using var scope = Services.CreateAsyncScope();
        return await query(scope.ServiceProvider.GetRequiredService<TContext>());
    }

    /// <summary>Consumers work in the background, so repeat the query until it fits, but not forever.</summary>
    public async Task<T> WaitForAsync<T>(Func<TContext, Task<T>> query, Func<T, bool> fits, CancellationToken cancel)
    {
        for (var attempt = 0; attempt < 200; attempt++)
        {
            var result = await QueryAsync(query);
            if (fits(result))
                return result;
            await Task.Delay(100, cancel);
        }
        throw new TimeoutException("The expected data did not appear in the database.");
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        await Task.WhenAll(_postgres.DisposeAsync().AsTask(), _kafka.DisposeAsync().AsTask());
        GC.SuppressFinalize(this);
    }
}
