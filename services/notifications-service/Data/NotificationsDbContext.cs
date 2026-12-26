using BuildingBlocks;
using Microsoft.EntityFrameworkCore;

namespace NotificationsService.Data;

/// <summary>A message that was sent to a customer.</summary>
public sealed class Notification
{
    public Guid Id { get; init; }
    public Guid UserId { get; init; }
    public Guid OrderId { get; init; }
    public required string Text { get; init; }
    public DateTimeOffset SentAt { get; init; }
}

public sealed class NotificationsDbContext(DbContextOptions<NotificationsDbContext> options) : DbContext(options)
{
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<ProcessedEvent> ProcessedEvents => Set<ProcessedEvent>();

    protected override void OnModelCreating(ModelBuilder model) => ProcessedEvent.Configure(model);
}
