using System.Text.Json;
using BuildingBlocks;
using DeliveryService.Data;
using Microsoft.EntityFrameworkCore;
using TestSupport;
using Xunit;

namespace DeliveryService.Tests;

public sealed class DeliveryApp : ServiceApp<Program, DeliveryDbContext>;

public sealed class DeliveryTests(DeliveryApp app) : IClassFixture<DeliveryApp>
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private readonly EventEnvelope<InventoryReserved> _reserved = DeliveryApp.NewEvent(
        Topics.InventoryReserved, new InventoryReserved(Guid.NewGuid(), Guid.NewGuid()));

    private Guid OrderId => _reserved.Payload.OrderId;

    [Fact]
    public async Task Reserved_order_from_Kafka_gets_a_shipment_and_an_event()
    {
        await app.SendAsync(OrderId, _reserved);

        var json = JsonDocument.Parse(
            await app.WaitForMessageAsync(Topics.DeliveryStarted, OrderId.ToString(), Cancel)).RootElement;
        var payload = json.GetProperty("payload");
        var shipment = await app.QueryAsync(db => db.Shipments.SingleAsync(s => s.OrderId == OrderId, Cancel));

        Assert.Equal("delivery.started", json.GetProperty("eventType").GetString());
        Assert.Equal(_reserved.CorrelationId, json.GetProperty("correlationId").GetString());
        Assert.Equal(OrderId, payload.GetProperty("orderId").GetGuid());
        Assert.Equal(_reserved.Payload.UserId, payload.GetProperty("userId").GetGuid());
        Assert.Equal(shipment.TrackingNumber, payload.GetProperty("trackingNumber").GetString());
        Assert.Matches("^SIM-[0-9A-F]{12}$", shipment.TrackingNumber);
    }

    [Fact]
    public async Task Same_event_twice_creates_one_shipment_and_one_event()
    {
        await app.ProcessAsync(_reserved, Cancel);
        await app.ProcessAsync(_reserved, Cancel);

        Assert.Equal(1, await app.QueryAsync(db => db.Shipments.CountAsync(s => s.OrderId == OrderId, Cancel)));
        Assert.Equal(1, await app.QueryAsync(db => db.OutboxMessages.CountAsync(m => m.Key == OrderId.ToString(), Cancel)));
    }
}
