using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.PostgreSql;
using Xunit;

namespace AuthService.Tests;

/// <summary>The real service with a real PostgreSQL in a temporary container, because the row lock needs one.</summary>
public sealed class AuthApp : WebApplicationFactory<Program>, IAsyncLifetime
{
    public const string Password = "correct-password";

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:18.7-alpine").Build();

    public TestClock Clock { get; } = new();

    public async ValueTask InitializeAsync() => await _postgres.StartAsync();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("ConnectionStrings:Database", _postgres.GetConnectionString());
        builder.UseSetting("Auth:PrivateKey", TestKeys.NewPrivateKey());
        builder.UseSetting("Seed:AlicePassword", Password);
        builder.UseSetting("Seed:BobPassword", Password);
        builder.ConfigureTestServices(services => services.AddSingleton<TimeProvider>(Clock));
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        await _postgres.DisposeAsync();
    }
}
