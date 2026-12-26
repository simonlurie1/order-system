using System.Net;
using System.Text.Json;
using BuildingBlocks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Xunit;

namespace BuildingBlocks.Tests;

/// <summary>Runs a tiny app with the shared setup, in memory and without a network.</summary>
public sealed class ServiceDefaultsTests : IAsyncLifetime
{
    private const string Secret = "secret-detail";
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private WebApplication _app = null!;
    private HttpClient _client = null!;
    private HealthCheckResult _health = HealthCheckResult.Healthy();

    public async ValueTask InitializeAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.AddServiceDefaults();
        builder.Services.AddHealthChecks().AddCheck("fake", () => _health);

        _app = builder.Build();
        _app.UseServiceDefaults();
        _app.MapHealthEndpoint();
        _app.MapGet("/ok", () => "ok");
        _app.MapGet("/fail", string () => throw new InvalidOperationException(Secret));

        await _app.StartAsync(Cancel);
        _client = _app.GetTestClient();
    }

    public async ValueTask DisposeAsync() => await _app.DisposeAsync();

    [Fact]
    public async Task Correlation_id_from_the_caller_is_returned()
    {
        var id = Guid.NewGuid().ToString();
        var response = await SendAsync("/ok", id);
        Assert.Equal(id, CorrelationId(response));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("not-a-guid")]
    public async Task Missing_or_invalid_correlation_id_is_replaced(string? sent)
    {
        var response = await SendAsync("/ok", sent);
        Assert.True(Guid.TryParse(CorrelationId(response), out _));
    }

    [Fact]
    public async Task Unhandled_error_returns_500_with_the_correlation_id_and_no_details()
    {
        var id = Guid.NewGuid().ToString();
        var response = await SendAsync("/fail", id);
        var body = await response.Content.ReadAsStringAsync(Cancel);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(id, CorrelationId(response));
        Assert.Equal(id, JsonDocument.Parse(body).RootElement.GetProperty("correlationId").GetString());
        Assert.DoesNotContain(Secret, body);
    }

    [Fact]
    public async Task Unknown_path_returns_404_in_the_same_format()
    {
        var response = await SendAsync("/missing");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Health_returns_200_when_every_check_passes()
    {
        var response = await SendAsync("/health");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("""{"status":"Healthy","checks":{"fake":"Healthy"}}""",
            await response.Content.ReadAsStringAsync(Cancel));
    }

    [Fact]
    public async Task Health_returns_503_without_the_reason_when_a_check_fails()
    {
        _health = HealthCheckResult.Unhealthy(Secret);
        var response = await SendAsync("/health");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("""{"status":"Unhealthy","checks":{"fake":"Unhealthy"}}""",
            await response.Content.ReadAsStringAsync(Cancel));
    }

    private Task<HttpResponseMessage> SendAsync(string path, string? correlationId = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, path);
        if (correlationId is not null)
            request.Headers.Add(CorrelationIdMiddleware.HeaderName, correlationId);
        return _client.SendAsync(request, Cancel);
    }

    private static string CorrelationId(HttpResponseMessage response) =>
        Assert.Single(response.Headers.GetValues(CorrelationIdMiddleware.HeaderName));
}
