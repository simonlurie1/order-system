using BuildingBlocks;
using Microsoft.EntityFrameworkCore;

namespace OrdersService.Data;

public enum OrderStatus
{
    Pending,  // Accepted, waiting for the inventory service.
    Reserved,
    Rejected,
    Shipped
}

public sealed class Order
{
    public Guid Id { get; init; }
    public Guid UserId { get; init; }
    /// <summary>Chosen by the client. Sending the same request again uses the same key.</summary>
    public Guid IdempotencyKey { get; init; }
    public OrderStatus Status { get; set; }
    public DateTimeOffset CreatedAt { get; init; }
    public required List<OrderItem> Items { get; init; }
}

public sealed class OrderItem
{
    public Guid OrderId { get; init; }
    public Guid ProductId { get; init; }
    public int Quantity { get; init; }
}

public sealed class OrdersDbContext(DbContextOptions<OrdersDbContext> options) : DbContext(options)
{
    /// <summary>The database refuses a second order with the same user and key, even at the same moment.</summary>
    public const string IdempotencyIndex = "ix_orders_user_id_idempotency_key";

    public DbSet<Order> Orders => Set<Order>();
    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();
    public DbSet<ProcessedEvent> ProcessedEvents => Set<ProcessedEvent>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<Order>(order =>
        {
            order.Property(o => o.Status).HasConversion<string>(); // Readable in the database.
            order.HasIndex(o => new { o.UserId, o.IdempotencyKey }).IsUnique().HasDatabaseName(IdempotencyIndex);
            order.HasMany(o => o.Items).WithOne().HasForeignKey(item => item.OrderId);
        });

        model.Entity<OrderItem>(item =>
        {
            item.ToTable("order_items");
            item.HasKey(i => new { i.OrderId, i.ProductId });
        });

        OutboxMessage.Configure(model);
        ProcessedEvent.Configure(model);
    }
}
