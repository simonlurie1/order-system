using BuildingBlocks;
using InventoryService.Data;
using Microsoft.EntityFrameworkCore;

namespace InventoryService;

// The parts of the events that this service reads and writes.
public sealed record OrderLine(Guid ProductId, int Quantity);
public sealed record OrderPlaced(Guid OrderId, Guid UserId, IReadOnlyList<OrderLine> Items);
public sealed record InventoryReserved(Guid OrderId, Guid UserId, IReadOnlyList<OrderLine> Items);
public sealed record InventoryRejected(Guid OrderId, Guid UserId, string Reason, Guid ProductId);

/// <summary>Takes the stock for a new order, all of it or nothing, and announces the result.</summary>
public sealed class ReserveStockHandler(InventoryDbContext db, TimeProvider clock) : IEventHandler<OrderPlaced>
{
    private const string BeforeStock = "before_stock";

    public async Task HandleAsync(EventEnvelope<OrderPlaced> message, CancellationToken cancel)
    {
        var order = message.Payload;
        if (order.Items is not { Count: > 0 } || order.Items.Any(item => item.Quantity < 1))
            throw new InvalidOperationException($"Order {order.OrderId} has no valid items.");

        // On rejection we undo the stock changes only. The transaction itself continues,
        // because it must still save the rejection and the fact that the event was handled.
        var transaction = db.Database.CurrentTransaction!;
        await transaction.CreateSavepointAsync(BeforeStock, cancel);

        var missing = await TakeStockAsync(order.Items, cancel);
        if (missing is { } productId)
        {
            await transaction.RollbackToSavepointAsync(BeforeStock, cancel);
            Announce(Topics.InventoryRejected,
                new InventoryRejected(order.OrderId, order.UserId, "out_of_stock", productId));
            return;
        }

        db.Reservations.AddRange(order.Items.Select(item => new Reservation
        {
            OrderId = order.OrderId, ProductId = item.ProductId, Quantity = item.Quantity, CreatedAt = clock.GetUtcNow()
        }));
        Announce(Topics.InventoryReserved, new InventoryReserved(order.OrderId, order.UserId, order.Items));

        void Announce<TPayload>(string topic, TPayload payload) =>
            db.OutboxMessages.Add(OutboxMessage.Create(
                topic, order.OrderId, message.CorrelationId, clock.GetUtcNow(), payload));
    }

    /// <summary>Returns the first product that does not have enough stock, or null when all were taken.</summary>
    private async Task<Guid?> TakeStockAsync(IReadOnlyList<OrderLine> items, CancellationToken cancel)
    {
        // Always the same order of products, so two orders never wait for each other (deadlock).
        foreach (var item in items.OrderBy(item => item.ProductId))
        {
            // Check and change in one command, so no other order can get in between.
            var updated = await db.Products
                .Where(product => product.Id == item.ProductId && product.Available >= item.Quantity)
                .ExecuteUpdateAsync(set => set.SetProperty(
                    product => product.Available, product => product.Available - item.Quantity), cancel);

            if (updated == 0)
                return item.ProductId;
        }
        return null;
    }
}
