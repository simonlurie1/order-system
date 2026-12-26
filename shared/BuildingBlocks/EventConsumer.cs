using System.Text.Json;
using Confluent.Kafka;
using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace BuildingBlocks;

/// <summary>
/// Background worker that reads one topic, one message at a time. It moves on (commits the offset) only after
/// the message was handled or put in the dead letter topic. If the service stops before that, Kafka
/// delivers the message again and <see cref="EventProcessor{TContext,TPayload}"/> prevents double work.
/// </summary>
public sealed class EventConsumer<TContext, TPayload>(
    string topic, ConsumerConfig config, IServiceScopeFactory scopes, IEventPublisher publisher,
    ILogger<EventConsumer<TContext, TPayload>> logger) : BackgroundService
    where TContext : DbContext
{
    private const int MaxAttempts = 3;
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var consumer = new ConsumerBuilder<string, string>(config)
            .SetLogHandler((_, message) => logger.LogWarning("Kafka client: {Message}", message.Message))
            .SetErrorHandler((_, error) => logger.LogWarning("Kafka client: {Reason}", error.Reason))
            .Build();
        consumer.Subscribe(topic);

        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    // The Kafka client has no async version of this call. It holds one thread while it waits.
                    var result = consumer.Consume(stoppingToken);
                    await HandleAsync(result.Message, stoppingToken);
                    consumer.Commit(result);
                }
                catch (KafkaException error)
                {
                    // Kafka is not available. A message that was handled but not committed will come again.
                    logger.LogWarning("Kafka error on {Topic}: {Reason}", topic, error.Error.Reason);
                    await Task.Delay(RetryDelay, stoppingToken);
                }
            }
        }
        finally
        {
            consumer.Close(); // Leaves the group now, so another copy can take over immediately.
        }
    }

    /// <summary>Returns only when it is safe to move on to the next message.</summary>
    private async Task HandleAsync(Message<string, string> message, CancellationToken cancel)
    {
        EventEnvelope<TPayload> content;
        try
        {
            content = Parse(message.Value);
        }
        catch (JsonException error)
        {
            // Trying again cannot help: the text will still be unreadable.
            logger.LogError(error, "Message {Key} on {Topic} cannot be read", message.Key, topic);
            await SendToDeadLetterAsync(message, cancel);
            return;
        }

        using var logScope = logger.BeginScope("CorrelationId:{CorrelationId}", content.CorrelationId);
        for (var attempt = 1; ;)
        {
            try
            {
                // A new scope for each attempt, so each one gets a clean DbContext.
                await using var scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<EventProcessor<TContext, TPayload>>()
                    .ProcessAsync(content, cancel);
                return;
            }
            catch (Exception error) when (IsDatabaseUnavailable(error))
            {
                // The message is fine, the database is not. Wait, or every order would become a dead letter.
                logger.LogWarning("Database is not available, waiting: {Reason}", error.GetBaseException().Message);
            }
            catch (Exception error) when (!cancel.IsCancellationRequested)
            {
                logger.LogError(error, "Attempt {Attempt} of {MaxAttempts} failed on {Topic}", attempt, MaxAttempts, topic);
                if (attempt++ == MaxAttempts)
                {
                    await SendToDeadLetterAsync(message, cancel);
                    return;
                }
            }

            await Task.Delay(RetryDelay, cancel);
        }
    }

    private static EventEnvelope<TPayload> Parse(string? content)
    {
        var message = JsonSerializer.Deserialize<EventEnvelope<TPayload>>(content ?? "null", JsonSerializerOptions.Web);
        return message is { Payload: not null } && message.EventId != Guid.Empty
            ? message
            : throw new JsonException("The message has no event id or no payload.");
    }

    private async Task SendToDeadLetterAsync(Message<string, string> message, CancellationToken cancel)
    {
        var deadLetterTopic = topic + Topics.DeadLetterSuffix;
        while (true)
        {
            try
            {
                await publisher.PublishAsync(deadLetterTopic, message.Key ?? "", message.Value ?? "", cancel);
                logger.LogError("Message {Key} moved to {Topic}", message.Key, deadLetterTopic);
                return;
            }
            catch (KafkaException error)
            {
                logger.LogWarning("Could not publish to {Topic}, will retry: {Reason}", deadLetterTopic, error.Error.Reason);
                await Task.Delay(RetryDelay, cancel);
            }
        }
    }

    // EF Core wraps the original error, so look at the inner errors too.
    private static bool IsDatabaseUnavailable(Exception? error) =>
        error is not null
        && (error is NpgsqlException { IsTransient: true } || IsDatabaseUnavailable(error.InnerException));
}

public static class EventConsumerExtensions
{
    /// <param name="builder">The service.</param>
    /// <param name="topic">The topic to read.</param>
    /// <param name="groupId">The service name. Copies of one service share the work; other services get their own copy.</param>
    public static WebApplicationBuilder AddEventConsumer<TContext, TPayload, THandler>(
        this WebApplicationBuilder builder, string topic, string groupId)
        where TContext : DbContext
        where THandler : class, IEventHandler<TPayload>
    {
        var config = new ConsumerConfig
        {
            BootstrapServers = builder.Configuration.Required("Kafka:BootstrapServers"),
            GroupId = groupId,
            EnableAutoCommit = false,                   // We decide when a message is done.
            AutoOffsetReset = AutoOffsetReset.Earliest  // A new service starts from the oldest message.
        };

        builder.AddEventPublisher(); // For the dead letter topic.
        builder.Services.AddScoped<IEventHandler<TPayload>, THandler>();
        builder.Services.AddScoped<EventProcessor<TContext, TPayload>>();
        builder.Services.AddSingleton<IHostedService>(services =>
            ActivatorUtilities.CreateInstance<EventConsumer<TContext, TPayload>>(services, topic, config));
        return builder;
    }
}
