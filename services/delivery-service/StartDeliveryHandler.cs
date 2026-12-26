using BuildingBlocks;
using DeliveryService.Data;

namespace DeliveryService;

// The parts of the events that this service reads and writes.
public sealed record InventoryReserved(Guid OrderId, Guid UserId);
public sealed record DeliveryStarted(Guid OrderId, Guid UserId, string TrackingNumber);

/// <summary>Creates a simulated shipment for an order whose stock was reserved, and announces it.</summary>
public sealed class StartDeliveryHandler(DeliveryDbContext db, TimeProvider clock) : IEventHandler<InventoryReserved>
{
    public Task HandleAsync(EventEnvelope<InventoryReserved> message, CancellationToken cancel)
    {
        var order = message.Payload;
        var now = clock.GetUtcNow();
        var trackingNumber = $"SIM-{Guid.NewGuid():N}"[..16].ToUpperInvariant();

        db.Shipments.Add(new Shipment { OrderId = order.OrderId, TrackingNumber = trackingNumber, StartedAt = now });
        db.OutboxMessages.Add(OutboxMessage.Create(
            Topics.DeliveryStarted, order.OrderId, message.CorrelationId, now,
            new DeliveryStarted(order.OrderId, order.UserId, trackingNumber)));

        return Task.CompletedTask; // EventProcessor saves both in one transaction.
    }
}
