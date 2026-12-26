using BuildingBlocks;
using NotificationsService.Data;

namespace NotificationsService;

// The parts of the events that this service reads.
public sealed record DeliveryStarted(Guid OrderId, Guid UserId, string TrackingNumber);
public sealed record InventoryRejected(Guid OrderId, Guid UserId);

/// <summary>Tells the customer how the order ended: it is on the way, or it was rejected.</summary>
public sealed class NotifyCustomerHandler(
    NotificationsDbContext db, INotificationSender sender, TimeProvider clock) :
    IEventHandler<DeliveryStarted>, IEventHandler<InventoryRejected>
{
    public Task HandleAsync(EventEnvelope<DeliveryStarted> message, CancellationToken cancel) =>
        NotifyAsync(message.Payload.UserId, message.Payload.OrderId,
            $"Your order is on the way. Tracking number: {message.Payload.TrackingNumber}.", cancel);

    public Task HandleAsync(EventEnvelope<InventoryRejected> message, CancellationToken cancel) =>
        NotifyAsync(message.Payload.UserId, message.Payload.OrderId,
            "Your order was cancelled because a product is out of stock.", cancel);

    private async Task NotifyAsync(Guid userId, Guid orderId, string text, CancellationToken cancel)
    {
        // A mail cannot be rolled back. If saving fails after this line, the customer gets the mail again:
        // twice is better than never.
        await sender.SendAsync(userId, text, cancel);

        db.Notifications.Add(new Notification
        {
            Id = Guid.CreateVersion7(), UserId = userId, OrderId = orderId, Text = text, SentAt = clock.GetUtcNow()
        });
    }
}
