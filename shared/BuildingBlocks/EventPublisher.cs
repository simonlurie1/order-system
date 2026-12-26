using Confluent.Kafka;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace BuildingBlocks;

public interface IEventPublisher
{
    /// <summary>Completes only after the message was stored by the broker. Throws when it was not.</summary>
    Task PublishAsync(string topic, string key, string content, CancellationToken cancel);
}

public sealed class KafkaEventPublisher(IProducer<string, string> producer) : IEventPublisher
{
    public Task PublishAsync(string topic, string key, string content, CancellationToken cancel) =>
        producer.ProduceAsync(topic, new Message<string, string> { Key = key, Value = content }, cancel);
}

public static class EventPublisherExtensions
{
    /// <summary>One Kafka producer for the whole service. Safe to call more than once.</summary>
    public static WebApplicationBuilder AddEventPublisher(this WebApplicationBuilder builder)
    {
        var config = new ProducerConfig
        {
            BootstrapServers = builder.Configuration.Required("Kafka:BootstrapServers"),
            Acks = Acks.All,           // The broker confirms only after the message is stored.
            EnableIdempotence = true,  // Internal retries of the client do not create duplicates.
            MessageTimeoutMs = 10_000  // Then give up, and the caller tries again.
        };

        builder.Services.TryAddSingleton(services =>
        {
            var logger = services.GetRequiredService<ILogger<KafkaEventPublisher>>();
            return new ProducerBuilder<string, string>(config)
                .SetLogHandler((_, message) => logger.LogWarning("Kafka client: {Message}", message.Message))
                .SetErrorHandler((_, error) => logger.LogWarning("Kafka client: {Reason}", error.Reason))
                .Build();
        });
        builder.Services.TryAddSingleton<IEventPublisher, KafkaEventPublisher>();
        return builder;
    }
}
