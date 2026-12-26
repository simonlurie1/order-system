using System.Security.Cryptography;
using System.Text;
using AuthService.Tokens;
using Microsoft.Extensions.Configuration;

namespace AuthService.Tests;

public static class TestKeys
{
    /// <summary>A new private key in the format the service expects: PEM, encoded as Base64.</summary>
    public static string NewPrivateKey()
    {
        using var rsa = RSA.Create(2048);
        return Convert.ToBase64String(Encoding.UTF8.GetBytes(rsa.ExportPkcs8PrivateKeyPem()));
    }

    public static SigningKey NewSigningKey() => new(new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?> { ["Auth:PrivateKey"] = NewPrivateKey() })
        .Build());
}
