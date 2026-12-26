using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace BuildingBlocks;

/// <summary>The format of every event in Kafka.</summary>
public sealed record EventEnvelope<TPayload>(
    Guid EventId, string EventType, DateTimeOffset OccurredAt, string CorrelationId, TPayload Payload);

/// <summary>
/// An event waiting to be sent to Kafka. It is saved in the same transaction as the change it describes,
/// so either both exist or neither does.
/// </summary>
public sealed class OutboxMessage
{
    public long Id { get; init; } // Assigned by the database. Messages are sent in this order.
    public required string Topic { get; init; }
    public required string Key { get; init; }
    public required string Content { get; init; }
    public required string CorrelationId { get; init; }
    public DateTimeOffset? PublishedAt { get; set; }

    public static OutboxMessage Create<TPayload>(
        string topic, Guid orderId, string correlationId, DateTimeOffset now, TPayload payload)
    {
        var envelope = new EventEnvelope<TPayload>(Guid.CreateVersion7(), topic, now, correlationId, payload);
        return new OutboxMessage
        {
            Topic = topic,
            Key = orderId.ToString(), // Same key, same partition: events of one order stay in order.
            Content = JsonSerializer.Serialize(envelope, JsonSerializerOptions.Web),
            CorrelationId = correlationId
        };
    }

    /// <summary>Call from OnModelCreating of a service that publishes events.</summary>
    public static void Configure(ModelBuilder model) =>
        model.Entity<OutboxMessage>(message =>
        {
            message.ToTable("outbox_messages");
            message.HasIndex(m => m.Id)
                .HasFilter("published_at IS NULL") // Small and fast, however many old messages there are.
                .HasDatabaseName("ix_outbox_messages_unpublished");
        });
}
