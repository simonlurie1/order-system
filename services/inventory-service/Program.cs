using BuildingBlocks;
using InventoryService;
using InventoryService.Data;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
builder.AddServiceDefaults();
builder.AddPostgres<InventoryDbContext>();
builder.AddKafkaHealthCheck();
builder.AddTokenAuthentication();
builder.AddOutbox<InventoryDbContext>();
builder.AddEventConsumer<InventoryDbContext, OrderPlaced, ReserveStockHandler>(
    Topics.OrderPlaced, groupId: "inventory-service");

var app = builder.Build();
app.UseServiceDefaults();
app.UseAuthentication(); // Who is calling?
app.UseAuthorization();  // Are they allowed?
app.MapHealthEndpoint();

app.MapGet("/products", (InventoryDbContext db, CancellationToken cancel) =>
    db.Products.AsNoTracking().OrderBy(product => product.Name).ToListAsync(cancel));

await app.MigrateDatabaseAsync<InventoryDbContext>();
app.Run();
