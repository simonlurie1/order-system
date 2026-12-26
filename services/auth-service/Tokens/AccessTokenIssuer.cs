using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AuthService.Data;
using BuildingBlocks;
using Microsoft.AspNetCore.WebUtilities;

namespace AuthService.Tokens;

/// <summary>Creates the short-lived signed token (JWT) that proves who the user is.</summary>
public sealed class AccessTokenIssuer(SigningKey signingKey, TimeProvider clock)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(15);

    public string Create(User user)
    {
        var now = clock.GetUtcNow();

        // How the token is signed, and with which key.
        var header = Encode(new { alg = "RS256", kid = SigningKey.KeyId });

        // Anyone can read this part, so it must not contain secrets.
        var payload = Encode(new
        {
            sub = user.Id,
            role = user.Role,
            iss = TokenDefaults.Issuer,
            aud = TokenDefaults.Audience,
            iat = now.ToUnixTimeSeconds(),
            exp = (now + Lifetime).ToUnixTimeSeconds(),
            jti = Guid.NewGuid()
        });

        // The signature covers both parts, so changing one character makes it invalid.
        var content = $"{header}.{payload}";
        return $"{content}.{Sign(content)}";
    }

    private string Sign(string content)
    {
        using var rsa = signingKey.CreatePrivateKey();
        var signature = rsa.SignData(
            Encoding.ASCII.GetBytes(content), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        return WebEncoders.Base64UrlEncode(signature);
    }

    // Object -> JSON -> text that is safe to put in a URL or a header.
    private static string Encode(object value) =>
        WebEncoders.Base64UrlEncode(JsonSerializer.SerializeToUtf8Bytes(value));
}
