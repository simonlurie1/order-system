using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace BuildingBlocks;

/// <summary>What a service does when an event arrives. Runs inside a transaction that it must not commit.</summary>
public interface IEventHandler<TPayload>
{
    Task HandleAsync(EventEnvelope<TPayload> message, CancellationToken cancel);
}

/// <summary>An event this service has already handled.</summary>
public sealed class ProcessedEvent
{
    public Guid EventId { get; init; }
    public DateTimeOffset ProcessedAt { get; init; }

    /// <summary>Call from OnModelCreating of a service that consumes events.</summary>
    public static void Configure(ModelBuilder model) =>
        model.Entity<ProcessedEvent>(processed =>
        {
            processed.ToTable("processed_events");
            processed.HasKey(p => p.EventId);
        });
}

/// <summary>
/// Handles an event once, even if Kafka delivers it more than once. The event id is saved in the same
/// transaction as the work, so there is never work without a record of it, or a record without the work.
/// </summary>
public sealed class EventProcessor<TContext, TPayload>(
    TContext db, IEventHandler<TPayload> handler, TimeProvider clock,
    ILogger<EventProcessor<TContext, TPayload>> logger)
    where TContext : DbContext
{
    public async Task ProcessAsync(EventEnvelope<TPayload> message, CancellationToken cancel)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancel);

        // If another copy of the event is being handled right now, this waits until that one is finished.
        var inserted = await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO processed_events (event_id, processed_at)
            VALUES ({message.EventId}, {clock.GetUtcNow()})
            ON CONFLICT DO NOTHING
            """, cancel);

        if (inserted == 0)
        {
            logger.LogInformation("Skipped {EventType} {EventId}, already handled", message.EventType, message.EventId);
            return;
        }

        await handler.HandleAsync(message, cancel);
        await db.SaveChangesAsync(cancel);
        await transaction.CommitAsync(cancel);
        logger.LogInformation("Handled {EventType} {EventId}", message.EventType, message.EventId);
    }
}
