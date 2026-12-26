using BuildingBlocks;
using Microsoft.EntityFrameworkCore;
using NotificationsService.Data;
using TestSupport;
using Xunit;

namespace NotificationsService.Tests;

public sealed class NotificationsApp : ServiceApp<Program, NotificationsDbContext>;

public sealed class NotificationTests(NotificationsApp app) : IClassFixture<NotificationsApp>
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private readonly Guid _orderId = Guid.NewGuid();
    private readonly Guid _userId = Guid.NewGuid();

    [Fact]
    public async Task Delivery_from_Kafka_sends_the_tracking_number_to_the_customer()
    {
        await app.SendAsync(_orderId, NotificationsApp.NewEvent(
            Topics.DeliveryStarted, new DeliveryStarted(_orderId, _userId, "SIM-123")));

        var notification = await WaitForNotificationAsync();
        Assert.Equal(_userId, notification.UserId);
        Assert.Equal("Your order is on the way. Tracking number: SIM-123.", notification.Text);
    }

    [Fact]
    public async Task Rejection_from_Kafka_tells_the_customer_that_the_product_is_out_of_stock()
    {
        await app.SendAsync(_orderId, NotificationsApp.NewEvent(
            Topics.InventoryRejected, new InventoryRejected(_orderId, _userId)));

        var notification = await WaitForNotificationAsync();
        Assert.Equal(_userId, notification.UserId);
        Assert.Contains("out of stock", notification.Text);
    }

    [Fact]
    public async Task Same_event_twice_sends_one_notification()
    {
        var message = NotificationsApp.NewEvent(
            Topics.DeliveryStarted, new DeliveryStarted(_orderId, _userId, "SIM-123"));
        await app.ProcessAsync(message, Cancel);
        await app.ProcessAsync(message, Cancel);
        Assert.Equal(1, await app.QueryAsync(db => db.Notifications.CountAsync(n => n.OrderId == _orderId, Cancel)));
    }

    private async Task<Notification> WaitForNotificationAsync() => (await app.WaitForAsync(
        db => db.Notifications.SingleOrDefaultAsync(n => n.OrderId == _orderId, Cancel), n => n is not null, Cancel))!;
}
