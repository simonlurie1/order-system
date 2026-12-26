using System.Net.Http.Json;
using BuildingBlocks;
using Microsoft.EntityFrameworkCore;
using OrdersService.Data;
using TestSupport;
using Xunit;

namespace OrdersService.Tests;

public sealed class OrdersKafkaApp : ServiceApp<Program, OrdersDbContext>;

/// <summary>How reports from the other services change the status of an order.</summary>
public sealed class OrderStatusTests(OrdersKafkaApp app) : IClassFixture<OrdersKafkaApp>
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private readonly Guid _userId = Guid.NewGuid();

    [Fact]
    public async Task Events_from_Kafka_move_the_order_to_shipped_and_the_user_sees_it()
    {
        var id = await AddOrderAsync();
        await app.SendAsync(id, Reserved(id));
        await WaitForStatusAsync(id, OrderStatus.Reserved);
        await app.SendAsync(id, Started(id));
        await WaitForStatusAsync(id, OrderStatus.Shipped);

        var order = await app.CreateClientFor(_userId).GetFromJsonAsync<OrderResponse>($"/orders/{id}", Cancel);
        Assert.Equal("Shipped", order!.Status);
    }

    [Fact]
    public async Task Rejection_from_Kafka_moves_the_order_to_rejected()
    {
        var id = await AddOrderAsync();
        await app.SendAsync(id, Rejected(id));
        await WaitForStatusAsync(id, OrderStatus.Rejected);
    }

    [Fact]
    public async Task Late_reservation_does_not_move_a_shipped_order_back()
    {
        var id = await AddOrderAsync();
        await app.ProcessAsync(Started(id), Cancel);
        await app.ProcessAsync(Reserved(id), Cancel);
        Assert.Equal(OrderStatus.Shipped, await GetStatusAsync(id));
    }

    [Fact]
    public async Task Rejected_order_stays_rejected()
    {
        var id = await AddOrderAsync();
        await app.ProcessAsync(Rejected(id), Cancel);
        await app.ProcessAsync(Reserved(id), Cancel);
        await app.ProcessAsync(Started(id), Cancel);
        Assert.Equal(OrderStatus.Rejected, await GetStatusAsync(id));
    }

    [Fact]
    public async Task Two_reports_at_the_same_moment_always_end_as_shipped()
    {
        for (var round = 0; round < 10; round++)
        {
            var id = await AddOrderAsync();
            await Task.WhenAll(app.ProcessAsync(Reserved(id), Cancel), app.ProcessAsync(Started(id), Cancel));
            Assert.Equal(OrderStatus.Shipped, await GetStatusAsync(id));
        }
    }

    [Fact]
    public async Task Only_the_reported_order_changes()
    {
        var (mine, other) = (await AddOrderAsync(), await AddOrderAsync());
        await app.ProcessAsync(Reserved(mine), Cancel);
        Assert.Equal(OrderStatus.Pending, await GetStatusAsync(other));
    }

    private static EventEnvelope<InventoryReserved> Reserved(Guid id) =>
        OrdersKafkaApp.NewEvent(Topics.InventoryReserved, new InventoryReserved(id));

    private static EventEnvelope<InventoryRejected> Rejected(Guid id) =>
        OrdersKafkaApp.NewEvent(Topics.InventoryRejected, new InventoryRejected(id));

    private static EventEnvelope<DeliveryStarted> Started(Guid id) =>
        OrdersKafkaApp.NewEvent(Topics.DeliveryStarted, new DeliveryStarted(id));

    private async Task<Guid> AddOrderAsync()
    {
        var order = new Order
        {
            Id = Guid.NewGuid(), UserId = _userId, IdempotencyKey = Guid.NewGuid(), Status = OrderStatus.Pending,
            CreatedAt = DateTimeOffset.UtcNow, Items = [new OrderItem { ProductId = Guid.NewGuid(), Quantity = 1 }]
        };
        await app.QueryAsync(db =>
        {
            db.Orders.Add(order);
            return db.SaveChangesAsync(Cancel);
        });
        return order.Id;
    }

    private Task<OrderStatus> GetStatusAsync(Guid id) =>
        app.QueryAsync(db => db.Orders.Where(o => o.Id == id).Select(o => o.Status).SingleAsync(Cancel));

    private Task WaitForStatusAsync(Guid id, OrderStatus expected) => app.WaitForAsync(
        db => db.Orders.Where(o => o.Id == id).Select(o => o.Status).SingleAsync(Cancel),
        status => status == expected, Cancel);
}
