using BuildingBlocks;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using OrdersService.Data;

namespace OrdersService;

/// <summary>The payload of the "order.placed" event.</summary>
public sealed record OrderPlaced(Guid OrderId, Guid UserId, IReadOnlyList<OrderLine> Items);

public sealed record OrderLine(Guid ProductId, int Quantity);

public sealed class OrderCreator(OrdersDbContext db, TimeProvider clock)
{
    /// <summary>Creates the order, or returns the existing one when this request was already handled.</summary>
    public async Task<Order> CreateAsync(
        Guid userId, Guid idempotencyKey, IReadOnlyList<OrderLine> lines, string correlationId,
        CancellationToken cancel)
    {
        if (await FindAsync(userId, idempotencyKey, cancel) is { } existing)
            return existing;

        var order = new Order
        {
            Id = Guid.CreateVersion7(),
            UserId = userId,
            IdempotencyKey = idempotencyKey,
            Status = OrderStatus.Pending,
            CreatedAt = clock.GetUtcNow(),
            Items = [.. lines.Select(line => new OrderItem { ProductId = line.ProductId, Quantity = line.Quantity })]
        };

        db.Orders.Add(order);
        db.OutboxMessages.Add(OutboxMessage.Create(
            Topics.OrderPlaced, order.Id, correlationId, order.CreatedAt, new OrderPlaced(order.Id, userId, lines)));

        try
        {
            // One call is one transaction: the order and its message are saved together.
            await db.SaveChangesAsync(cancel);
            return order;
        }
        catch (DbUpdateException error) when (error.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName: OrdersDbContext.IdempotencyIndex
        })
        {
            // The same request arrived twice at the same moment and the other one was saved first.
            db.ChangeTracker.Clear();
            return (await FindAsync(userId, idempotencyKey, cancel))!;
        }
    }

    private Task<Order?> FindAsync(Guid userId, Guid idempotencyKey, CancellationToken cancel) =>
        db.Orders.AsNoTracking().Include(order => order.Items).SingleOrDefaultAsync(
            order => order.UserId == userId && order.IdempotencyKey == idempotencyKey, cancel);
}
