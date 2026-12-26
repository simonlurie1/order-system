using System.Security.Cryptography;
using System.Text;
using BuildingBlocks;
using Microsoft.IdentityModel.Tokens;

namespace AuthService.Tokens;

/// <summary>The RSA key pair. The private half exists only in this service.</summary>
public sealed class SigningKey
{
    /// <summary>Tells other services which public key to use. Change it when the key is replaced.</summary>
    public const string KeyId = "key-1";

    private readonly RSAParameters _privateKey;

    public SigningKey(IConfiguration configuration)
    {
        // The key is a PEM file encoded as Base64, because an environment variable is a single line.
        var pem = Encoding.UTF8.GetString(Convert.FromBase64String(configuration.Required("Auth:PrivateKey")));
        using var rsa = RSA.Create();
        rsa.ImportFromPem(pem);
        _privateKey = rsa.ExportParameters(includePrivateParameters: true);
    }

    /// <summary>A new object for each use, because RSA objects are not guaranteed to be thread safe.</summary>
    public RSA CreatePrivateKey() => RSA.Create(_privateKey);

    /// <summary>The public half, in the standard JWKS format.</summary>
    public object PublicKeySet => new
    {
        keys = new[]
        {
            new
            {
                kty = "RSA",
                use = "sig",
                alg = "RS256",
                kid = KeyId,
                n = Base64UrlEncoder.Encode(_privateKey.Modulus),
                e = Base64UrlEncoder.Encode(_privateKey.Exponent)
            }
        }
    };
}
