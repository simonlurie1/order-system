using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Security.Cryptography;
using BuildingBlocks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace BuildingBlocks.Tests;

/// <summary>A service that checks tokens, and a small server that publishes the public key.</summary>
public sealed class TokenAuthenticationTests : IAsyncLifetime
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private readonly RSA _rsa = RSA.Create(2048);
    private WebApplication _keyServer = null!;
    private WebApplication _app = null!;
    private HttpClient _client = null!;

    public async ValueTask InitializeAsync()
    {
        var publicKey = _rsa.ExportParameters(includePrivateParameters: false);
        var keyBuilder = WebApplication.CreateBuilder();
        keyBuilder.WebHost.UseUrls("http://127.0.0.1:0");
        _keyServer = keyBuilder.Build();
        _keyServer.MapGet("/keys", () => new
        {
            keys = new[]
            {
                new
                {
                    kty = "RSA", kid = "key-1",
                    n = Base64UrlEncoder.Encode(publicKey.Modulus), e = Base64UrlEncoder.Encode(publicKey.Exponent)
                }
            }
        });
        await _keyServer.StartAsync(Cancel);

        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Configuration["Auth:JwksUrl"] = $"{_keyServer.Urls.Single()}/keys";
        builder.AddServiceDefaults();
        builder.AddTokenAuthentication();
        _app = builder.Build();
        _app.UseServiceDefaults();
        _app.UseAuthentication();
        _app.UseAuthorization();
        _app.MapGet("/me", (ClaimsPrincipal user) => user.FindFirstValue("sub"));
        await _app.StartAsync(Cancel);
        _client = _app.GetTestClient();
    }

    public async ValueTask DisposeAsync()
    {
        await _app.DisposeAsync();
        await _keyServer.DisposeAsync();
        _rsa.Dispose();
    }

    [Fact]
    public async Task Valid_token_is_accepted_and_identifies_the_user()
    {
        var response = await SendAsync(CreateToken());
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("user-1", await response.Content.ReadAsStringAsync(Cancel));
    }

    [Fact]
    public async Task Missing_token_is_rejected_in_the_common_error_format()
    {
        var response = await SendAsync(null);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Changed_payload_is_rejected()
    {
        var mine = CreateToken().Split('.');
        var other = CreateToken(subject: "user-2").Split('.');
        await AssertRejectedAsync($"{mine[0]}.{other[1]}.{mine[2]}");
    }

    [Fact]
    public Task Expired_token_is_rejected() =>
        AssertRejectedAsync(CreateToken(expires: DateTime.UtcNow.AddMinutes(-1)));

    [Fact]
    public Task Token_for_another_audience_is_rejected() => AssertRejectedAsync(CreateToken(audience: "other"));

    [Fact]
    public Task Token_from_another_issuer_is_rejected() => AssertRejectedAsync(CreateToken(issuer: "other"));

    [Fact]
    public async Task Token_signed_with_another_key_is_rejected()
    {
        using var attacker = RSA.Create(2048);
        await AssertRejectedAsync(CreateToken(new SigningCredentials(
            new RsaSecurityKey(attacker) { KeyId = "key-1" }, SecurityAlgorithms.RsaSha256)));
    }

    [Fact]
    public Task Unsigned_token_is_rejected()
    {
        var header = Base64UrlEncoder.Encode("""{"alg":"none"}""");
        return AssertRejectedAsync($"{header}.{CreateToken().Split('.')[1]}.");
    }

    [Fact]
    public Task Token_signed_with_the_public_key_as_a_shared_secret_is_rejected() =>
        AssertRejectedAsync(CreateToken(new SigningCredentials(
            new SymmetricSecurityKey(_rsa.ExportSubjectPublicKeyInfo()) { KeyId = "key-1" },
            SecurityAlgorithms.HmacSha256)));

    private string CreateToken(
        SigningCredentials? credentials = null, string subject = "user-1", DateTime? expires = null,
        string issuer = TokenDefaults.Issuer, string audience = TokenDefaults.Audience) =>
        new JsonWebTokenHandler { SetDefaultTimesOnTokenCreation = false }.CreateToken(new SecurityTokenDescriptor
        {
            Issuer = issuer,
            Audience = audience,
            Expires = expires ?? DateTime.UtcNow.AddMinutes(15),
            Claims = new Dictionary<string, object> { ["sub"] = subject },
            SigningCredentials = credentials
                ?? new SigningCredentials(new RsaSecurityKey(_rsa) { KeyId = "key-1" }, SecurityAlgorithms.RsaSha256)
        });

    private Task<HttpResponseMessage> SendAsync(string? token)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "/me");
        if (token is not null)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return _client.SendAsync(request, Cancel);
    }

    private async Task AssertRejectedAsync(string token) =>
        Assert.Equal(HttpStatusCode.Unauthorized, (await SendAsync(token)).StatusCode);
}
