using BuildingBlocks;
using Microsoft.EntityFrameworkCore;

namespace DeliveryService.Data;

public sealed class Shipment
{
    public Guid OrderId { get; init; }
    public required string TrackingNumber { get; init; }
    public DateTimeOffset StartedAt { get; init; }
}

public sealed class DeliveryDbContext(DbContextOptions<DeliveryDbContext> options) : DbContext(options)
{
    public DbSet<Shipment> Shipments => Set<Shipment>();
    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();
    public DbSet<ProcessedEvent> ProcessedEvents => Set<ProcessedEvent>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<Shipment>().HasKey(shipment => shipment.OrderId); // One shipment for each order.
        OutboxMessage.Configure(model);
        ProcessedEvent.Configure(model);
    }
}
