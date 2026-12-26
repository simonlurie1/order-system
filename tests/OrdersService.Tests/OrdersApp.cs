using BuildingBlocks;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.PostgreSql;
using TestSupport;
using Xunit;

namespace OrdersService.Tests;

/// <summary>The real service with a real PostgreSQL. Kafka is replaced, and the tests sign their own tokens.</summary>
public sealed class OrdersApp : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:18.7-alpine").Build();
    private readonly TestTokens _tokens = new();

    public FakeEventPublisher Publisher { get; } = new();

    public async ValueTask InitializeAsync() => await _postgres.StartAsync();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("ConnectionStrings:Database", _postgres.GetConnectionString());
        builder.UseSetting("Kafka:BootstrapServers", "127.0.0.1:1"); // Nothing listens there.
        builder.UseSetting("Auth:JwksUrl", "http://not-used");
        builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<IEventPublisher>(Publisher);
            _tokens.Trust(services);
        });
    }

    public HttpClient CreateClientFor(Guid userId) => _tokens.SignIn(CreateClient(), userId);

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        await _postgres.DisposeAsync();
    }
}
