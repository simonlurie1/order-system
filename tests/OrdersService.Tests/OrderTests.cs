using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BuildingBlocks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OrdersService.Data;
using Xunit;

namespace OrdersService.Tests;

public sealed class OrderTests(OrdersApp app) : IClassFixture<OrdersApp>
{
    private static readonly Guid Book = Guid.NewGuid();
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private readonly Guid _userId = Guid.NewGuid(); // A new user for every test.

    [Fact]
    public async Task New_order_is_accepted_and_saved_as_pending()
    {
        var response = await PostAsync(_userId, Guid.NewGuid(), Line(Book, 2));
        var created = await ReadAsync(response);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Equal($"/orders/{created.Id}", response.Headers.Location?.ToString());

        var saved = await app.CreateClientFor(_userId)
            .GetFromJsonAsync<OrderResponse>($"/orders/{created.Id}", Cancel);
        Assert.Equal("Pending", saved!.Status);
        Assert.Equal([new OrderLine(Book, 2)], saved.Items);
    }

    [Fact]
    public async Task New_order_publishes_one_event_in_the_agreed_format()
    {
        var correlationId = Guid.NewGuid().ToString();
        var order = await ReadAsync(await PostAsync(_userId, Guid.NewGuid(), [Line(Book, 2)], correlationId));

        var message = await app.Publisher.WaitForOrderAsync(order.Id, Cancel);
        var json = JsonDocument.Parse(message.Content).RootElement;
        var payload = json.GetProperty("payload");

        Assert.Equal("order.placed", message.Topic);
        Assert.Equal("order.placed", json.GetProperty("eventType").GetString());
        Assert.True(json.GetProperty("eventId").TryGetGuid(out _));
        Assert.True(json.GetProperty("occurredAt").TryGetDateTimeOffset(out _));
        Assert.Equal(correlationId, json.GetProperty("correlationId").GetString());
        Assert.Equal(order.Id, payload.GetProperty("orderId").GetGuid());
        Assert.Equal(_userId, payload.GetProperty("userId").GetGuid());
        Assert.Equal(Book, payload.GetProperty("items")[0].GetProperty("productId").GetGuid());
        Assert.Equal(2, payload.GetProperty("items")[0].GetProperty("quantity").GetInt32());
    }

    [Fact]
    public async Task Sending_the_same_request_twice_creates_one_order_and_one_event()
    {
        var key = Guid.NewGuid();
        var first = await ReadAsync(await PostAsync(_userId, key, Line(Book, 1)));
        await app.Publisher.WaitForOrderAsync(first.Id, Cancel);
        var second = await ReadAsync(await PostAsync(_userId, key, Line(Book, 1)));

        Assert.Equal(first.Id, second.Id);
        Assert.Equal((1, 1), await CountAsync());
    }

    [Fact]
    public async Task Ten_identical_requests_at_once_create_one_order_and_one_event()
    {
        var key = Guid.NewGuid();
        var responses = await Task.WhenAll(
            Enumerable.Range(0, 10).Select(_ => PostAsync(_userId, key, Line(Book, 1))));

        Assert.All(responses, response => Assert.Equal(HttpStatusCode.Accepted, response.StatusCode));
        var orders = await Task.WhenAll(responses.Select(ReadAsync));
        Assert.Single(orders.Select(order => order.Id).Distinct());
        Assert.Equal((1, 1), await CountAsync());
    }

    [Fact]
    public async Task Same_key_with_other_items_is_a_conflict()
    {
        var key = Guid.NewGuid();
        await PostAsync(_userId, key, Line(Book, 1));
        var response = await PostAsync(_userId, key, Line(Book, 5));
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task Two_users_may_use_the_same_key()
    {
        var key = Guid.NewGuid();
        var mine = await ReadAsync(await PostAsync(_userId, key, Line(Book, 1)));
        var theirs = await ReadAsync(await PostAsync(Guid.NewGuid(), key, Line(Book, 1)));
        Assert.NotEqual(mine.Id, theirs.Id);
    }

    [Fact]
    public async Task User_cannot_see_the_order_of_another_user()
    {
        var order = await ReadAsync(await PostAsync(_userId, Guid.NewGuid(), Line(Book, 1)));
        var other = app.CreateClientFor(Guid.NewGuid());

        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"/orders/{order.Id}", Cancel)).StatusCode);
        Assert.Empty((await other.GetFromJsonAsync<OrderResponse[]>("/orders", Cancel))!);
        Assert.Single((await app.CreateClientFor(_userId).GetFromJsonAsync<OrderResponse[]>("/orders", Cancel))!);
    }

    public static TheoryData<string> InvalidBodies => new(
        "{}",
        """{"items":[]}""",
        """{"items":[null]}""",
        """{"items":[{"quantity":1}]}""",
        """{"items":[{"productId":"11111111-1111-1111-1111-111111111111","quantity":0}]}""",
        """{"items":[{"productId":"11111111-1111-1111-1111-111111111111","quantity":101}]}""",
        """{"items":[{"productId":"11111111-1111-1111-1111-111111111111","quantity":1},{"productId":"11111111-1111-1111-1111-111111111111","quantity":1}]}""");

    [Theory]
    [MemberData(nameof(InvalidBodies))]
    public async Task Invalid_items_are_rejected_with_the_common_error_format(string body)
    {
        var response = await SendAsync(_userId, Guid.NewGuid().ToString(), new StringContent(
            body, System.Text.Encoding.UTF8, "application/json"));
        var error = await response.Content.ReadFromJsonAsync<JsonElement>(Cancel);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True(error.GetProperty("errors").TryGetProperty("items", out _));
        Assert.True(error.TryGetProperty("correlationId", out _));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("not-a-uuid")]
    public async Task Missing_or_invalid_key_is_rejected(string? key)
    {
        var response = await SendAsync(_userId, key, JsonContent.Create(new { items = new[] { Line(Book, 1) } }));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Order_is_accepted_while_Kafka_is_down_and_published_when_it_returns()
    {
        app.Publisher.IsDown = true;
        OrderResponse order;
        try
        {
            var response = await PostAsync(_userId, Guid.NewGuid(), Line(Book, 1));
            Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
            order = await ReadAsync(response);

            await Task.Delay(1500, Cancel); // Enough for several attempts.
            Assert.Empty(app.Publisher.ForOrder(order.Id));
        }
        finally
        {
            app.Publisher.IsDown = false;
        }

        await app.Publisher.WaitForOrderAsync(order.Id, Cancel);
    }

    private static OrderLine Line(Guid productId, int quantity) => new(productId, quantity);

    private Task<HttpResponseMessage> PostAsync(Guid userId, Guid key, params OrderLine[] lines) =>
        PostAsync(userId, key, lines, null);

    private Task<HttpResponseMessage> PostAsync(Guid userId, Guid key, OrderLine[] lines, string? correlationId) =>
        SendAsync(userId, key.ToString(), JsonContent.Create(new { items = lines }), correlationId);

    private Task<HttpResponseMessage> SendAsync(
        Guid userId, string? key, HttpContent content, string? correlationId = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/orders") { Content = content };
        if (key is not null)
            request.Headers.Add(OrderEndpoints.IdempotencyHeader, key);
        if (correlationId is not null)
            request.Headers.Add(CorrelationIdMiddleware.HeaderName, correlationId);
        return app.CreateClientFor(userId).SendAsync(request, Cancel);
    }

    private static async Task<OrderResponse> ReadAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<OrderResponse>(Cancel))!;

    /// <summary>How many orders this test's user has, and how many messages were saved for them.</summary>
    private async Task<(int Orders, int Messages)> CountAsync()
    {
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OrdersDbContext>();
        return (
            await db.Orders.CountAsync(order => order.UserId == _userId, Cancel),
            await db.OutboxMessages.CountAsync(m => m.Content.Contains(_userId.ToString()), Cancel));
    }
}
