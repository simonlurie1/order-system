using BuildingBlocks;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace InventoryService.Tests;

/// <summary>The rules of the stock, checked directly against the database without Kafka in the middle.</summary>
public sealed class ReservationTests(InventoryApp app)
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Order_with_enough_stock_is_reserved()
    {
        var product = await app.AddProductAsync(5, Cancel);
        var order = Order(new OrderLine(product, 2));

        await ProcessAsync(order);

        Assert.Equal(3, await app.GetStockAsync(product, Cancel));
        Assert.Equal([Topics.InventoryReserved], await GetResultsAsync(order));
        Assert.Equal(1, await CountReservationsAsync(order));
    }

    [Fact]
    public async Task Order_without_enough_stock_is_rejected_and_the_stock_does_not_change()
    {
        var product = await app.AddProductAsync(1, Cancel);
        var order = Order(new OrderLine(product, 2));

        await ProcessAsync(order);

        Assert.Equal(1, await app.GetStockAsync(product, Cancel));
        Assert.Equal([Topics.InventoryRejected], await GetResultsAsync(order));
        Assert.Equal(0, await CountReservationsAsync(order));
    }

    [Fact]
    public async Task Order_with_one_missing_product_gives_back_the_products_already_taken()
    {
        // Products are taken in the order of their id, so run both ways to be sure one is taken first.
        var (first, second) = (await app.AddProductAsync(5, Cancel), await app.AddProductAsync(5, Cancel));
        foreach (var (inStock, tooMany) in new[] { (first, second), (second, first) })
        {
            var order = Order(new OrderLine(inStock, 1), new OrderLine(tooMany, 6));
            await ProcessAsync(order);
            Assert.Equal([Topics.InventoryRejected], await GetResultsAsync(order));
        }

        Assert.Equal(5, await app.GetStockAsync(first, Cancel));
        Assert.Equal(5, await app.GetStockAsync(second, Cancel));
    }

    [Fact]
    public async Task Unknown_product_is_rejected()
    {
        var order = Order(new OrderLine(Guid.NewGuid(), 1));
        await ProcessAsync(order);
        Assert.Equal([Topics.InventoryRejected], await GetResultsAsync(order));
    }

    [Fact]
    public async Task Same_event_twice_takes_the_stock_once()
    {
        var product = await app.AddProductAsync(5, Cancel);
        var order = Order(new OrderLine(product, 1));

        await ProcessAsync(order);
        await ProcessAsync(order);

        Assert.Equal(4, await app.GetStockAsync(product, Cancel));
        Assert.Single(await GetResultsAsync(order));
    }

    [Fact]
    public async Task Same_event_ten_times_at_once_takes_the_stock_once()
    {
        var product = await app.AddProductAsync(50, Cancel);
        var order = Order(new OrderLine(product, 1));

        await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => ProcessAsync(order)));

        Assert.Equal(49, await app.GetStockAsync(product, Cancel));
        Assert.Single(await GetResultsAsync(order));
    }

    [Fact]
    public async Task Twenty_orders_at_once_for_five_items_reserve_exactly_five()
    {
        var product = await app.AddProductAsync(5, Cancel);
        var orders = Enumerable.Range(0, 20).Select(_ => Order(new OrderLine(product, 1))).ToList();

        await Task.WhenAll(orders.Select(ProcessAsync));

        var results = new List<string>();
        foreach (var order in orders)
            results.AddRange(await GetResultsAsync(order));
        Assert.Equal(0, await app.GetStockAsync(product, Cancel));
        Assert.Equal(5, results.Count(topic => topic == Topics.InventoryReserved));
        Assert.Equal(15, results.Count(topic => topic == Topics.InventoryRejected));
    }

    [Fact]
    public async Task Orders_with_the_same_products_in_opposite_order_do_not_block_each_other()
    {
        var (a, b) = (await app.AddProductAsync(100, Cancel), await app.AddProductAsync(100, Cancel));

        await Task.WhenAll(Enumerable.Range(0, 20).Select(i => ProcessAsync(i % 2 == 0
            ? Order(new OrderLine(a, 1), new OrderLine(b, 1))
            : Order(new OrderLine(b, 1), new OrderLine(a, 1)))));

        Assert.Equal(80, await app.GetStockAsync(a, Cancel));
        Assert.Equal(80, await app.GetStockAsync(b, Cancel));
    }

    [Fact]
    public async Task Failed_handling_leaves_no_trace_so_the_event_can_be_tried_again()
    {
        var order = Order();
        await Assert.ThrowsAsync<InvalidOperationException>(() => ProcessAsync(order));
        Assert.False(await app.QueryAsync(db => db.ProcessedEvents.AnyAsync(p => p.EventId == order.EventId, Cancel)));
    }

    [Fact]
    public async Task Database_refuses_a_negative_stock()
    {
        var product = await app.AddProductAsync(1, Cancel);
        var error = await Assert.ThrowsAsync<PostgresException>(() => app.QueryAsync(db => db.Products
            .Where(p => p.Id == product)
            .ExecuteUpdateAsync(set => set.SetProperty(p => p.Available, -1), Cancel)));
        Assert.Equal(PostgresErrorCodes.CheckViolation, error.SqlState);
    }

    private static EventEnvelope<OrderPlaced> Order(params OrderLine[] items) =>
        InventoryApp.NewEvent(Topics.OrderPlaced, new OrderPlaced(Guid.NewGuid(), Guid.NewGuid(), items));

    private Task ProcessAsync(EventEnvelope<OrderPlaced> order) => app.ProcessAsync(order, Cancel);

    private Task<List<string>> GetResultsAsync(EventEnvelope<OrderPlaced> order) =>
        app.QueryAsync(db => db.OutboxMessages
            .Where(message => message.Key == order.Payload.OrderId.ToString())
            .Select(message => message.Topic).ToListAsync(Cancel));

    private Task<int> CountReservationsAsync(EventEnvelope<OrderPlaced> order) =>
        app.QueryAsync(db => db.Reservations.CountAsync(r => r.OrderId == order.Payload.OrderId, Cancel));
}
