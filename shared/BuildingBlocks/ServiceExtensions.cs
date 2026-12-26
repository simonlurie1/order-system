using System.Text.Json;
using Confluent.Kafka;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;

namespace BuildingBlocks;

/// <summary>The setup every service shares, so each Program.cs stays short.</summary>
public static class ServiceExtensions
{
    internal static readonly TimeSpan HealthTimeout = TimeSpan.FromSeconds(4);

    /// <summary>Structured logs, and one error format for the whole system.</summary>
    public static WebApplicationBuilder AddServiceDefaults(this WebApplicationBuilder builder)
    {
        builder.Logging.ClearProviders();
        builder.Logging.AddJsonConsole(options =>
        {
            options.IncludeScopes = true; // Without this the correlation id is not printed.
            options.UseUtcTimestamp = true;
            options.TimestampFormat = "yyyy-MM-ddTHH:mm:ss.fffZ";
        });

        builder.Services.AddProblemDetails(options =>
            options.CustomizeProblemDetails = context =>
                context.ProblemDetails.Extensions["correlationId"] = context.HttpContext.TraceIdentifier);

        // Code asks this for the time, so tests can replace the clock.
        builder.Services.AddSingleton(TimeProvider.System);

        return builder;
    }

    /// <summary>A health check for Kafka.</summary>
    public static WebApplicationBuilder AddKafkaHealthCheck(this WebApplicationBuilder builder)
    {
        var bootstrapServers = builder.Configuration.Required("Kafka:BootstrapServers");

        builder.Services.AddSingleton<IAdminClient>(services =>
        {
            var logger = services.GetRequiredService<ILogger<KafkaHealthCheck>>();
            return new AdminClientBuilder(new AdminClientConfig { BootstrapServers = bootstrapServers })
                .SetLogHandler((_, message) => logger.LogWarning("Kafka client: {Message}", message.Message))
                .SetErrorHandler((_, error) => logger.LogWarning("Kafka client: {Reason}", error.Reason))
                .Build();
        });
        builder.Services.AddHealthChecks().AddCheck<KafkaHealthCheck>("kafka", timeout: HealthTimeout);
        return builder;
    }

    /// <summary>The order matters: each middleware wraps the ones after it.</summary>
    public static WebApplication UseServiceDefaults(this WebApplication app)
    {
        app.UseMiddleware<CorrelationIdMiddleware>();  // First, so every later log line has the id.
        app.UseMiddleware<RequestLoggingMiddleware>(); // Outside the error handler, so it sees the final status.
        app.UseExceptionHandler();                     // Turns an unhandled exception into a 500 response.
        app.UseStatusCodePages();                      // Gives empty errors, such as 404, the same format.
        return app;
    }

    /// <summary>GET /health returns 200 when every check passes and 503 otherwise.</summary>
    public static WebApplication MapHealthEndpoint(this WebApplication app)
    {
        app.MapHealthChecks("/health", new HealthCheckOptions { ResponseWriter = WriteHealthAsync })
            .AllowAnonymous(); // Docker calls it without a token.
        return app;
    }

    // The endpoint is public, so it names the failing part but never the exception.
    private static Task WriteHealthAsync(HttpContext context, HealthReport report) =>
        context.Response.WriteAsJsonAsync(
            new
            {
                status = report.Status.ToString(),
                checks = report.Entries.ToDictionary(entry => entry.Key, entry => entry.Value.Status.ToString())
            },
            JsonSerializerOptions.Web,
            context.RequestAborted);
}
