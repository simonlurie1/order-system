using System.Security.Claims;
using BuildingBlocks;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using OrdersService.Data;

namespace OrdersService;

public sealed record CreateOrderRequest(IReadOnlyList<OrderLine?>? Items);

public sealed record OrderResponse(
    Guid Id, string Status, DateTimeOffset CreatedAt, IReadOnlyList<OrderLine> Items)
{
    public static OrderResponse From(Order order) => new(
        order.Id, order.Status.ToString(), order.CreatedAt,
        [.. order.Items.Select(item => new OrderLine(item.ProductId, item.Quantity))]);
}

public static class OrderEndpoints
{
    public const string IdempotencyHeader = "Idempotency-Key";
    private const int MaxLines = 20;
    private const int MaxQuantity = 100;
    private const int MaxListed = 50;

    public static void MapOrderEndpoints(this WebApplication app)
    {
        app.MapPost("/orders", CreateAsync);
        app.MapGet("/orders", ListAsync);
        app.MapGet("/orders/{id:guid}", GetAsync);
    }

    // 202 Accepted: the order is saved, but the stock is checked later by another service.
    private static async Task<Results<Accepted<OrderResponse>, ProblemHttpResult>> CreateAsync(
        CreateOrderRequest request, [FromHeader(Name = IdempotencyHeader)] string? idempotencyKey,
        ClaimsPrincipal user, HttpContext context, OrderCreator creator, CancellationToken cancel)
    {
        if (!Guid.TryParse(idempotencyKey, out var key))
            return Invalid(IdempotencyHeader, "The header is required and must be a UUID.");

        if (FindProblem(request) is { } problem)
            return Invalid("items", problem);

        List<OrderLine> lines = [.. request.Items!.Select(line => line!)];
        var order = await creator.CreateAsync(user.GetUserId(), key, lines, context.TraceIdentifier, cancel);

        // A key identifies one request. The same key with other items is a mistake in the client.
        if (!order.Items.Select(item => new OrderLine(item.ProductId, item.Quantity)).ToHashSet().SetEquals(lines))
            return TypedResults.Problem("This idempotency key was already used for a different order.", statusCode: 409);

        return TypedResults.Accepted($"/orders/{order.Id}", OrderResponse.From(order));
    }

    private static async Task<Ok<List<OrderResponse>>> ListAsync(
        ClaimsPrincipal user, OrdersDbContext db, CancellationToken cancel)
    {
        var userId = user.GetUserId();
        var orders = await db.Orders.AsNoTracking().Include(order => order.Items)
            .Where(order => order.UserId == userId)
            .OrderByDescending(order => order.CreatedAt)
            .Take(MaxListed)
            .ToListAsync(cancel);
        return TypedResults.Ok(orders.ConvertAll(OrderResponse.From));
    }

    // Another user's order gives 404, exactly like an order that does not exist.
    private static async Task<Results<Ok<OrderResponse>, NotFound>> GetAsync(
        Guid id, ClaimsPrincipal user, OrdersDbContext db, CancellationToken cancel)
    {
        var userId = user.GetUserId();
        var order = await db.Orders.AsNoTracking().Include(o => o.Items)
            .SingleOrDefaultAsync(o => o.Id == id && o.UserId == userId, cancel);
        return order is null ? TypedResults.NotFound() : TypedResults.Ok(OrderResponse.From(order));
    }

    private static string? FindProblem(CreateOrderRequest request)
    {
        if (request.Items is not { Count: > 0 and <= MaxLines } items)
            return $"Send between 1 and {MaxLines} items.";
        if (items.Any(item => item is null || item.ProductId == Guid.Empty || item.Quantity is < 1 or > MaxQuantity))
            return $"Every item needs a productId and a quantity between 1 and {MaxQuantity}.";
        if (items.DistinctBy(item => item!.ProductId).Count() != items.Count)
            return "Each product may appear only once.";
        return null;
    }

    private static ProblemHttpResult Invalid(string field, string message) =>
        TypedResults.Problem(new HttpValidationProblemDetails(
            new Dictionary<string, string[]> { [field] = [message] }) { Status = 400 });
}
