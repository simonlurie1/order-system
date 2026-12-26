using InventoryService.Data;
using InventoryService.Tests;
using Microsoft.EntityFrameworkCore;
using TestSupport;
using Xunit;

[assembly: AssemblyFixture(typeof(InventoryApp))] // All test classes share one service and its containers.

namespace InventoryService.Tests;

public sealed class InventoryApp : ServiceApp<Program, InventoryDbContext>
{
    public Task<int> GetStockAsync(Guid productId, CancellationToken cancel) =>
        QueryAsync(db => db.Products.Where(p => p.Id == productId).Select(p => p.Available).SingleAsync(cancel));

    /// <summary>Every test uses its own products, so tests do not disturb each other.</summary>
    public async Task<Guid> AddProductAsync(int available, CancellationToken cancel)
    {
        var product = new Product { Id = Guid.NewGuid(), Name = "Test product", Available = available };
        await QueryAsync(db =>
        {
            db.Products.Add(product);
            return db.SaveChangesAsync(cancel);
        });
        return product.Id;
    }
}
