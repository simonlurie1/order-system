namespace NotificationsService;

/// <summary>Hides how a message reaches the customer. A real mail service would be another implementation.</summary>
public interface INotificationSender
{
    Task SendAsync(Guid userId, string text, CancellationToken cancel);
}

/// <summary>A simulated mail: it is only written to the log.</summary>
public sealed class LogNotificationSender(ILogger<LogNotificationSender> logger) : INotificationSender
{
    public Task SendAsync(Guid userId, string text, CancellationToken cancel)
    {
        logger.LogInformation("Simulated mail to user {UserId}: {Text}", userId, text);
        return Task.CompletedTask;
    }
}
