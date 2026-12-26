using BuildingBlocks;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace AuthService.Data;

public static class DemoUsers
{
    /// <summary>Adds the two demo users if they are missing.</summary>
    public static async Task AddDemoUsersAsync(this WebApplication app)
    {
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AuthDbContext>();
        var hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher<User>>();

        await AddUserAsync("alice@example.com", app.Configuration.Required("Seed:AlicePassword"));
        await AddUserAsync("bob@example.com", app.Configuration.Required("Seed:BobPassword"));
        await db.SaveChangesAsync();

        async Task AddUserAsync(string email, string password)
        {
            if (await db.Users.AnyAsync(user => user.Email == email))
                return;

            var user = new User { Id = Guid.CreateVersion7(), Email = email, PasswordHash = "", Role = "customer" };
            user.PasswordHash = hasher.HashPassword(user, password);
            db.Users.Add(user);
        }
    }
}
