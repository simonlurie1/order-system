using BuildingBlocks;
using Microsoft.EntityFrameworkCore;

namespace InventoryService.Data;

public sealed class Product
{
    public Guid Id { get; init; }
    public required string Name { get; init; }
    /// <summary>How many can still be ordered.</summary>
    public int Available { get; set; }
}

/// <summary>Stock that was taken for an order.</summary>
public sealed class Reservation
{
    public Guid OrderId { get; init; }
    public Guid ProductId { get; init; }
    public int Quantity { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
}

public sealed class InventoryDbContext(DbContextOptions<InventoryDbContext> options) : DbContext(options)
{
    public DbSet<Product> Products => Set<Product>();
    public DbSet<Reservation> Reservations => Set<Reservation>();
    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();
    public DbSet<ProcessedEvent> ProcessedEvents => Set<ProcessedEvent>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<Product>(product =>
        {
            // A second safety net: even a bug in the code cannot save a negative stock.
            product.ToTable(table => table.HasCheckConstraint("ck_products_available", "available >= 0"));

            // Demo products: normal stock, one last item, and none.
            product.HasData(
                new Product { Id = new("11111111-1111-1111-1111-111111111111"), Name = "Mechanical keyboard", Available = 100 },
                new Product { Id = new("22222222-2222-2222-2222-222222222222"), Name = "Desk lamp", Available = 1 },
                new Product { Id = new("33333333-3333-3333-3333-333333333333"), Name = "Wireless mouse", Available = 0 });
        });

        model.Entity<Reservation>(reservation =>
        {
            reservation.HasKey(r => new { r.OrderId, r.ProductId });
            reservation.HasOne<Product>().WithMany().HasForeignKey(r => r.ProductId);
        });

        OutboxMessage.Configure(model);
        ProcessedEvent.Configure(model);
    }
}
