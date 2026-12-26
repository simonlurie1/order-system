using Confluent.Kafka;
using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace BuildingBlocks;

/// <summary>
/// Background worker that sends saved messages to Kafka and marks them as published.
/// If it stops between sending and marking, the message is sent again later. That is why
/// every consumer must handle the same event twice.
/// </summary>
public sealed class OutboxPublisher<TContext>(
    IServiceScopeFactory scopes, IEventPublisher publisher, TimeProvider clock,
    ILogger<OutboxPublisher<TContext>> logger) : BackgroundService
    where TContext : DbContext
{
    private const int BatchSize = 50;
    private static readonly TimeSpan IdleDelay = TimeSpan.FromMilliseconds(500);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var published = 0;
            try
            {
                published = await PublishBatchAsync(stoppingToken);
            }
            catch (Exception error) when (!stoppingToken.IsCancellationRequested)
            {
                // Nothing is lost: the messages are still in the table, so try again.
                logger.LogError(error, "Outbox publishing failed, will retry");
            }

            if (published < BatchSize) // Nothing more is waiting right now.
                await Task.Delay(IdleDelay, stoppingToken);
        }
    }

    private async Task<int> PublishBatchAsync(CancellationToken cancel)
    {
        // This worker lives as long as the service, so it opens a scope to get a short-lived DbContext.
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TContext>();
        await using var transaction = await db.Database.BeginTransactionAsync(cancel);

        // The lock makes a second copy of the service wait, so messages are not sent twice or out of order.
        var messages = await db.Set<OutboxMessage>()
            .FromSql($"""
                SELECT * FROM outbox_messages
                WHERE published_at IS NULL
                ORDER BY id
                LIMIT {BatchSize}
                FOR UPDATE
                """)
            .ToListAsync(cancel);

        var published = 0;
        foreach (var message in messages)
        {
            using var logScope = logger.BeginScope("CorrelationId:{CorrelationId}", message.CorrelationId);
            try
            {
                await publisher.PublishAsync(message.Topic, message.Key, message.Content, cancel);
            }
            catch (KafkaException error)
            {
                // Stop here, so a later message does not overtake this one. Keep what was already sent.
                logger.LogWarning("Could not publish to {Topic}, will retry: {Reason}",
                    message.Topic, error.Error.Reason);
                break;
            }

            message.PublishedAt = clock.GetUtcNow();
            published++;
            logger.LogInformation("Published {Topic} for order {OrderId}", message.Topic, message.Key);
        }

        await db.SaveChangesAsync(cancel);
        await transaction.CommitAsync(cancel);
        return published;
    }
}

public static class OutboxExtensions
{
    public static WebApplicationBuilder AddOutbox<TContext>(this WebApplicationBuilder builder)
        where TContext : DbContext
    {
        builder.AddEventPublisher();
        builder.Services.AddHostedService<OutboxPublisher<TContext>>();
        return builder;
    }
}
