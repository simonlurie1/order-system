using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace BuildingBlocks;

/// <summary>
/// Gives every request one id, so all the log lines it causes can be found together.
/// The caller may send the id; otherwise a new one is created.
/// </summary>
public sealed class CorrelationIdMiddleware(RequestDelegate next, ILogger<CorrelationIdMiddleware> logger)
{
    public const string HeaderName = "X-Correlation-Id";

    public async Task InvokeAsync(HttpContext context)
    {
        // Accept only a GUID: the value comes from outside and ends up in our logs and events.
        var correlationId = Guid.TryParse(context.Request.Headers[HeaderName], out var received)
            ? received.ToString()
            : Guid.NewGuid().ToString();

        context.TraceIdentifier = correlationId;

        // Set the header at the last moment, because the error handler clears headers set earlier.
        context.Response.OnStarting(() =>
        {
            context.Response.Headers[HeaderName] = correlationId;
            return Task.CompletedTask;
        });

        // Everything logged inside this scope carries the id.
        using (logger.BeginScope("CorrelationId:{CorrelationId}", correlationId))
        {
            await next(context);
        }
    }
}
