using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace BuildingBlocks;

public static class Database
{
    /// <summary>The service's own database: a connection pool, the DbContext and a health check.</summary>
    public static WebApplicationBuilder AddPostgres<TContext>(this WebApplicationBuilder builder)
        where TContext : DbContext
    {
        var connectionString = builder.Configuration.Required("ConnectionStrings:Database");

        // The pool is thread safe, so the whole service shares one.
        builder.Services.AddSingleton(_ => NpgsqlDataSource.Create(connectionString));

        // The DbContext is not thread safe, so each request gets its own (scoped).
        builder.Services.AddDbContext<TContext>((services, options) => options
            .UseNpgsql(services.GetRequiredService<NpgsqlDataSource>())
            .UseSnakeCaseNamingConvention());

        builder.Services.AddHealthChecks()
            .AddCheck<PostgresHealthCheck>("postgres", timeout: ServiceExtensions.HealthTimeout);
        return builder;
    }

    /// <summary>Creates or updates the tables.</summary>
    public static async Task MigrateDatabaseAsync<TContext>(this WebApplication app)
        where TContext : DbContext
    {
        await using var scope = app.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<TContext>().Database.MigrateAsync();
    }
}
