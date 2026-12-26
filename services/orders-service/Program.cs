using BuildingBlocks;
using OrdersService;
using OrdersService.Data;

const string GroupId = "orders-service";

var builder = WebApplication.CreateBuilder(args);
builder.AddServiceDefaults();
builder.AddPostgres<OrdersDbContext>();
builder.AddKafkaHealthCheck();
builder.AddTokenAuthentication();
builder.AddOutbox<OrdersDbContext>();
builder.AddEventConsumer<OrdersDbContext, InventoryReserved, OrderStatusHandler>(Topics.InventoryReserved, GroupId);
builder.AddEventConsumer<OrdersDbContext, InventoryRejected, OrderStatusHandler>(Topics.InventoryRejected, GroupId);
builder.AddEventConsumer<OrdersDbContext, DeliveryStarted, OrderStatusHandler>(Topics.DeliveryStarted, GroupId);
builder.Services.AddScoped<OrderCreator>(); // Scoped, because it uses the DbContext.

var app = builder.Build();
app.UseServiceDefaults();
app.UseAuthentication(); // Who is calling?
app.UseAuthorization();  // Are they allowed?
app.MapHealthEndpoint();
app.MapOrderEndpoints();

await app.MigrateDatabaseAsync<OrdersDbContext>();
app.Run();
