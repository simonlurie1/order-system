using BuildingBlocks;
using NotificationsService;
using NotificationsService.Data;

const string GroupId = "notifications-service";

var builder = WebApplication.CreateBuilder(args);
builder.AddServiceDefaults();
builder.AddPostgres<NotificationsDbContext>();
builder.AddKafkaHealthCheck();
builder.Services.AddSingleton<INotificationSender, LogNotificationSender>();
builder.AddEventConsumer<NotificationsDbContext, DeliveryStarted, NotifyCustomerHandler>(Topics.DeliveryStarted, GroupId);
builder.AddEventConsumer<NotificationsDbContext, InventoryRejected, NotifyCustomerHandler>(Topics.InventoryRejected, GroupId);

// No token check: users never call this service. It works only with events.
var app = builder.Build();
app.UseServiceDefaults();
app.MapHealthEndpoint();

await app.MigrateDatabaseAsync<NotificationsDbContext>();
app.Run();
