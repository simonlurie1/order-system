using System.Net;
using System.Net.Http.Json;
using AuthService.Data;
using AuthService.Tokens;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AuthService.Tests;

public sealed class AuthFlowTests(AuthApp app) : IClassFixture<AuthApp>
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    // Cookies are sent by hand, so a test can also send an old one.
    private readonly HttpClient _client =
        app.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });

    [Fact]
    public async Task Login_returns_an_access_token_and_a_protected_cookie()
    {
        var response = await LoginAsync();
        var body = await response.Content.ReadFromJsonAsync<TokenResponse>(Cancel);
        var cookie = Assert.Single(response.Headers.GetValues("Set-Cookie")).ToLowerInvariant();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(900, body!.ExpiresIn);
        Assert.NotEmpty(body.AccessToken);
        Assert.Contains("httponly", cookie);
        Assert.Contains("secure", cookie);
        Assert.Contains("samesite=strict", cookie);
        Assert.Contains("path=/auth", cookie);
    }

    [Theory]
    [InlineData("alice@example.com", "wrong")]
    [InlineData("nobody@example.com", AuthApp.Password)]
    [InlineData(null, null)]
    public async Task Login_with_wrong_details_is_rejected(string? email, string? password)
    {
        var response = await LoginAsync(email, password);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.False(response.Headers.Contains("Set-Cookie"));
    }

    [Fact]
    public async Task Refresh_replaces_the_token()
    {
        var first = RefreshToken(await LoginAsync());
        var response = await PostAsync("/auth/refresh", first);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotEqual(first, RefreshToken(response));
    }

    [Fact]
    public async Task Using_an_old_token_again_revokes_the_whole_family()
    {
        var old = RefreshToken(await LoginAsync());
        var current = RefreshToken(await PostAsync("/auth/refresh", old));

        await AssertRejectedAsync(old);
        await AssertRejectedAsync(current);
    }

    [Fact]
    public async Task Revoking_one_login_does_not_affect_another()
    {
        var phone = RefreshToken(await LoginAsync());
        var laptop = RefreshToken(await LoginAsync());

        await PostAsync("/auth/logout", phone);

        await AssertRejectedAsync(phone);
        Assert.Equal(HttpStatusCode.OK, (await PostAsync("/auth/refresh", laptop)).StatusCode);
    }

    [Fact]
    public async Task Two_refreshes_at_once_with_one_token_give_one_success()
    {
        var token = RefreshToken(await LoginAsync());

        var responses = await Task.WhenAll(
            Enumerable.Range(0, 5).Select(_ => PostAsync("/auth/refresh", token)));

        var success = Assert.Single(responses, response => response.StatusCode == HttpStatusCode.OK);
        // The others looked like a stolen token, so the winner is revoked too.
        await AssertRejectedAsync(RefreshToken(success));
    }

    [Fact]
    public async Task Refresh_token_expires_after_seven_days()
    {
        var token = RefreshToken(await LoginAsync());
        app.Clock.Advance(RefreshTokenService.Lifetime);
        await AssertRejectedAsync(token);
    }

    [Fact]
    public async Task Refresh_without_a_known_token_is_rejected()
    {
        await AssertRejectedAsync(null);
        await AssertRejectedAsync("made-up");
    }

    [Fact]
    public async Task Database_holds_only_hashes()
    {
        var token = RefreshToken(await LoginAsync());

        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AuthDbContext>();

        Assert.False(await db.RefreshTokens.AnyAsync(t => t.TokenHash == token, Cancel));
        var hashes = await db.Users.Select(user => user.PasswordHash).ToListAsync(Cancel);
        Assert.DoesNotContain(AuthApp.Password, hashes);
        Assert.Equal(hashes.Count, hashes.Distinct().Count()); // Same password, different salt.
    }

    private Task<HttpResponseMessage> LoginAsync(
        string? email = "alice@example.com", string? password = AuthApp.Password) =>
        _client.PostAsJsonAsync("/auth/login", new LoginRequest(email, password), Cancel);

    private Task<HttpResponseMessage> PostAsync(string path, string? refreshToken)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path);
        if (refreshToken is not null)
            request.Headers.Add("Cookie", $"{AuthEndpoints.RefreshCookie}={refreshToken}");
        return _client.SendAsync(request, Cancel);
    }

    private async Task AssertRejectedAsync(string? refreshToken) =>
        Assert.Equal(HttpStatusCode.Unauthorized, (await PostAsync("/auth/refresh", refreshToken)).StatusCode);

    private static string RefreshToken(HttpResponseMessage response)
    {
        response.EnsureSuccessStatusCode();
        return Assert.Single(response.Headers.GetValues("Set-Cookie")).Split(';')[0].Split('=', 2)[1];
    }
}
