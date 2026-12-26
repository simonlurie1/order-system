using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AuthService.Data;
using AuthService.Tokens;
using BuildingBlocks;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace AuthService.Tests;

/// <summary>Describes the access token step by step. These tests need no database.</summary>
public sealed class AccessTokenTests
{
    private readonly TestClock _clock = new();
    private readonly SigningKey _key = TestKeys.NewSigningKey();
    private readonly User _user = new()
    {
        Id = Guid.NewGuid(), Email = "a@example.com", PasswordHash = "secret-hash", Role = "customer"
    };

    private string[] CreateParts() => new AccessTokenIssuer(_key, _clock).Create(_user).Split('.');

    private static JsonElement Decode(string part) =>
        JsonDocument.Parse(Base64UrlEncoder.DecodeBytes(part)).RootElement;

    [Fact]
    public void Step1_token_has_three_base64url_parts()
    {
        var parts = CreateParts();
        Assert.Equal(3, parts.Length);
        Assert.All(parts, part => Assert.Matches("^[A-Za-z0-9_-]+$", part)); // No '+', '/' or '='.
    }

    [Fact]
    public void Step2_header_names_the_algorithm_and_the_key()
    {
        var header = Decode(CreateParts()[0]);
        Assert.Equal("RS256", header.GetProperty("alg").GetString());
        Assert.Equal(SigningKey.KeyId, header.GetProperty("kid").GetString());
    }

    [Fact]
    public void Step3_payload_says_who_for_whom_and_until_when()
    {
        var payload = Decode(CreateParts()[1]);
        var now = _clock.GetUtcNow().ToUnixTimeSeconds();

        Assert.Equal(_user.Id.ToString(), payload.GetProperty("sub").GetString());
        Assert.Equal("customer", payload.GetProperty("role").GetString());
        Assert.Equal(TokenDefaults.Issuer, payload.GetProperty("iss").GetString());
        Assert.Equal(TokenDefaults.Audience, payload.GetProperty("aud").GetString());
        Assert.Equal(now, payload.GetProperty("iat").GetInt64());
        Assert.Equal(now + 15 * 60, payload.GetProperty("exp").GetInt64());
    }

    [Fact]
    public void Step4_every_token_has_its_own_id()
    {
        string? Id() => Decode(CreateParts()[1]).GetProperty("jti").GetString();
        Assert.NotEqual(Id(), Id());
    }

    [Fact]
    public void Step5_signature_covers_header_and_payload()
    {
        var parts = CreateParts();
        using var rsa = _key.CreatePrivateKey();

        Assert.True(rsa.VerifyData(
            Encoding.ASCII.GetBytes($"{parts[0]}.{parts[1]}"),
            Base64UrlEncoder.DecodeBytes(parts[2]),
            HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1));
    }

    [Fact]
    public async Task Step6_a_standard_library_accepts_it_with_the_public_key_only()
    {
        var token = string.Join('.', CreateParts());
        var publicKeys = new JsonWebKeySet(JsonSerializer.Serialize(_key.PublicKeySet));

        var result = await new JsonWebTokenHandler().ValidateTokenAsync(token, new TokenValidationParameters
        {
            ValidIssuer = TokenDefaults.Issuer,
            ValidAudience = TokenDefaults.Audience,
            ValidAlgorithms = ["RS256"],
            IssuerSigningKeys = publicKeys.GetSigningKeys()
        });

        Assert.True(result.IsValid, result.Exception?.Message);
    }

    [Fact]
    public void Public_key_set_does_not_contain_the_private_key()
    {
        var key = JsonSerializer.SerializeToElement(_key.PublicKeySet).GetProperty("keys")[0];
        Assert.Equal(["kty", "use", "alg", "kid", "n", "e"], key.EnumerateObject().Select(p => p.Name));
    }
}
