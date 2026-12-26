using BuildingBlocks;
using Microsoft.EntityFrameworkCore;
using OrdersService.Data;

namespace OrdersService;

// The parts of the events that this service reads.
public sealed record InventoryReserved(Guid OrderId);
public sealed record InventoryRejected(Guid OrderId);
public sealed record DeliveryStarted(Guid OrderId);

/// <summary>
/// Updates the status of an order when another service reports progress. The reports come from different topics,
/// so "delivery started" may arrive before "reserved". That is why each step names the statuses it may follow:
/// an order moves forward only, and a late report changes nothing.
/// </summary>
public sealed class OrderStatusHandler(OrdersDbContext db, ILogger<OrderStatusHandler> logger) :
    IEventHandler<InventoryReserved>, IEventHandler<InventoryRejected>, IEventHandler<DeliveryStarted>
{
    public Task HandleAsync(EventEnvelope<InventoryReserved> message, CancellationToken cancel) =>
        MoveAsync(message.Payload.OrderId, OrderStatus.Reserved, [OrderStatus.Pending], cancel);

    public Task HandleAsync(EventEnvelope<InventoryRejected> message, CancellationToken cancel) =>
        MoveAsync(message.Payload.OrderId, OrderStatus.Rejected, [OrderStatus.Pending], cancel);

    public Task HandleAsync(EventEnvelope<DeliveryStarted> message, CancellationToken cancel) =>
        MoveAsync(message.Payload.OrderId, OrderStatus.Shipped, [OrderStatus.Pending, OrderStatus.Reserved], cancel);

    private async Task MoveAsync(Guid orderId, OrderStatus next, OrderStatus[] allowedBefore, CancellationToken cancel)
    {
        // Check and change in one command, because two reports can be handled at the same moment.
        var updated = await db.Orders
            .Where(order => order.Id == orderId && allowedBefore.Contains(order.Status))
            .ExecuteUpdateAsync(set => set.SetProperty(order => order.Status, next), cancel);

        if (updated == 1)
            logger.LogInformation("Order {OrderId} is now {Status}", orderId, next);
        else
            logger.LogInformation("Order {OrderId} was not changed to {Status}", orderId, next);
    }
}
