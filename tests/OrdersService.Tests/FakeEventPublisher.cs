using System.Collections.Concurrent;
using BuildingBlocks;
using Confluent.Kafka;

namespace OrdersService.Tests;

public sealed record PublishedEvent(string Topic, string Key, string Content);

/// <summary>Takes the place of Kafka: remembers what was sent, and can act as if Kafka is down.</summary>
public sealed class FakeEventPublisher : IEventPublisher
{
    private readonly ConcurrentQueue<PublishedEvent> _published = new();

    public volatile bool IsDown;

    public Task PublishAsync(string topic, string key, string content, CancellationToken cancel)
    {
        if (IsDown)
            throw new KafkaException(new Error(ErrorCode.Local_MsgTimedOut));
        _published.Enqueue(new PublishedEvent(topic, key, content));
        return Task.CompletedTask;
    }

    public PublishedEvent[] ForOrder(Guid orderId) =>
        [.. _published.Where(message => message.Key == orderId.ToString())];

    /// <summary>The publisher runs in the background, so wait for it, but not forever.</summary>
    public async Task<PublishedEvent> WaitForOrderAsync(Guid orderId, CancellationToken cancel)
    {
        for (var attempt = 0; attempt < 100; attempt++)
        {
            if (ForOrder(orderId) is [var message, ..])
                return message;
            await Task.Delay(100, cancel);
        }
        throw new TimeoutException($"No event was published for order {orderId}.");
    }
}
