using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace OrdersService.Tests;

public sealed class ServiceTests(OrdersApp app) : IClassFixture<OrdersApp>
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Health_is_open_and_names_the_part_that_failed()
    {
        var response = await app.CreateClient().GetAsync("/health", Cancel);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal(
            """{"status":"Unhealthy","checks":{"postgres":"Healthy","kafka":"Unhealthy"}}""",
            await response.Content.ReadAsStringAsync(Cancel));
    }

    [Theory]
    [InlineData("/orders")]
    [InlineData("/orders/00000000-0000-0000-0000-000000000001")]
    [InlineData("/unknown")]
    public async Task Every_other_path_needs_a_token(string path)
    {
        var response = await app.CreateClient().GetAsync(path, Cancel);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Service_does_not_start_without_a_connection_string()
    {
        await using var broken = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(host => host.UseSetting("ConnectionStrings:Database", ""));
        var error = Assert.Throws<InvalidOperationException>(() => broken.CreateClient());
        Assert.Contains("ConnectionStrings:Database", error.Message);
    }
}
