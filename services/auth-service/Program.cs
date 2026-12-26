using AuthService;
using AuthService.Data;
using AuthService.Tokens;
using BuildingBlocks;
using Microsoft.AspNetCore.Identity;

var builder = WebApplication.CreateBuilder(args);
builder.AddServiceDefaults();
builder.AddPostgres<AuthDbContext>();

// Slow, salted password hash (PBKDF2). The count follows the OWASP recommendation for SHA-512.
builder.Services.Configure<PasswordHasherOptions>(options => options.IterationCount = 210_000);
builder.Services.AddSingleton<IPasswordHasher<User>, PasswordHasher<User>>();

builder.Services.AddSingleton(new SigningKey(builder.Configuration)); // Now, so a bad key stops the startup.
builder.Services.AddSingleton<AccessTokenIssuer>();
builder.Services.AddScoped<RefreshTokenService>(); // Scoped, because it uses the DbContext.

var app = builder.Build();
app.UseServiceDefaults();
app.MapHealthEndpoint();
app.MapAuthEndpoints();

await app.MigrateDatabaseAsync<AuthDbContext>();
await app.AddDemoUsersAsync();
app.Run();
