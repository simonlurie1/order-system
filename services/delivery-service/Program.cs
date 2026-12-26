using BuildingBlocks;
using DeliveryService;
using DeliveryService.Data;

var builder = WebApplication.CreateBuilder(args);
builder.AddServiceDefaults();
builder.AddPostgres<DeliveryDbContext>();
builder.AddKafkaHealthCheck();
builder.AddOutbox<DeliveryDbContext>();
builder.AddEventConsumer<DeliveryDbContext, InventoryReserved, StartDeliveryHandler>(
    Topics.InventoryReserved, groupId: "delivery-service");

// No token check: users never call this service. It works only with events.
var app = builder.Build();
app.UseServiceDefaults();
app.MapHealthEndpoint();

await app.MigrateDatabaseAsync<DeliveryDbContext>();
app.Run();
