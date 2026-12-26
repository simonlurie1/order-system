using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BuildingBlocks;
using InventoryService.Data;
using Xunit;

namespace InventoryService.Tests;

/// <summary>The whole way: a message goes into Kafka and the answer comes out of Kafka.</summary>
public sealed class ConsumerTests(InventoryApp app)
{
    private const string DeadLetters = Topics.OrderPlaced + Topics.DeadLetterSuffix;
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Order_from_Kafka_is_reserved_and_announced_in_the_agreed_format()
    {
        var product = await app.AddProductAsync(5, Cancel);
        var order = Order(new OrderLine(product, 2));
        await SendAsync(order);

        var json = JsonDocument.Parse(await WaitAsync(Topics.InventoryReserved, order)).RootElement;
        var payload = json.GetProperty("payload");

        Assert.Equal("inventory.reserved", json.GetProperty("eventType").GetString());
        Assert.Equal(order.CorrelationId, json.GetProperty("correlationId").GetString());
        Assert.NotEqual(order.EventId, json.GetProperty("eventId").GetGuid()); // A new event, with its own id.
        Assert.Equal(order.Payload.OrderId, payload.GetProperty("orderId").GetGuid());
        Assert.Equal(order.Payload.UserId, payload.GetProperty("userId").GetGuid());
        Assert.Equal(3, await app.GetStockAsync(product, Cancel));
    }

    [Fact]
    public async Task Rejection_says_which_product_is_missing()
    {
        var product = await app.AddProductAsync(0, Cancel);
        var order = Order(new OrderLine(product, 1));
        await SendAsync(order);

        var payload = JsonDocument.Parse(await WaitAsync(Topics.InventoryRejected, order))
            .RootElement.GetProperty("payload");

        Assert.Equal("out_of_stock", payload.GetProperty("reason").GetString());
        Assert.Equal(product, payload.GetProperty("productId").GetGuid());
    }

    [Fact]
    public async Task Event_delivered_twice_takes_the_stock_once()
    {
        var product = await app.AddProductAsync(5, Cancel);
        var order = Order(new OrderLine(product, 1));
        await SendAsync(order);
        await SendAsync(order);

        // One partition is read in order, so when this one is done, both copies are done too.
        var last = Order(new OrderLine(product, 1));
        await SendAsync(last);
        await WaitAsync(Topics.InventoryReserved, last);

        Assert.Equal(3, await app.GetStockAsync(product, Cancel));
    }

    [Theory]
    [InlineData("this is not JSON")]
    [InlineData("{}")]
    public async Task Unreadable_message_goes_to_the_dead_letters_and_does_not_stop_the_others(string content)
    {
        var key = Guid.NewGuid().ToString();
        await app.SendAsync(Topics.OrderPlaced, key, content);
        Assert.Equal(content, await app.WaitForMessageAsync(DeadLetters, key, Cancel));

        var order = Order(new OrderLine(await app.AddProductAsync(1, Cancel), 1));
        await SendAsync(order);
        await WaitAsync(Topics.InventoryReserved, order);
    }

    [Fact]
    public async Task Message_that_keeps_failing_goes_to_the_dead_letters()
    {
        var order = Order(); // No items, so the handler refuses it every time.
        await SendAsync(order);
        await WaitAsync(DeadLetters, order);
    }

    [Fact]
    public async Task Products_need_a_token_and_show_the_stock()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await app.CreateClient().GetAsync("/products", Cancel)).StatusCode);

        var id = await app.AddProductAsync(7, Cancel);
        var products = await app.CreateClientFor(Guid.NewGuid()).GetFromJsonAsync<Product[]>("/products", Cancel);
        Assert.Equal(7, products!.Single(product => product.Id == id).Available);
    }

    [Fact]
    public async Task Health_is_open_and_checks_the_database_and_Kafka() =>
        Assert.Equal(
            """{"status":"Healthy","checks":{"postgres":"Healthy","kafka":"Healthy"}}""",
            await app.CreateClient().GetStringAsync("/health", Cancel));

    private static EventEnvelope<OrderPlaced> Order(params OrderLine[] items) =>
        InventoryApp.NewEvent(Topics.OrderPlaced, new OrderPlaced(Guid.NewGuid(), Guid.NewGuid(), items));

    private Task SendAsync(EventEnvelope<OrderPlaced> order) => app.SendAsync(order.Payload.OrderId, order);

    private Task<string> WaitAsync(string topic, EventEnvelope<OrderPlaced> order) =>
        app.WaitForMessageAsync(topic, order.Payload.OrderId.ToString(), Cancel);
}
