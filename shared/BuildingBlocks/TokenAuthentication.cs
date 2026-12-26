using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace BuildingBlocks;

/// <summary>Values that the token issuer and every service that checks tokens must agree on.</summary>
public static class TokenDefaults
{
    public const string Issuer = "order-system-auth";
    public const string Audience = "order-system";
}

/// <summary>Checks access tokens with the public key only, so a service here can never create one.</summary>
public static class TokenAuthentication
{
    public static WebApplicationBuilder AddTokenAuthentication(this WebApplicationBuilder builder)
    {
        var jwksUrl = builder.Configuration.Required("Auth:JwksUrl");

        builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options =>
        {
            // Downloads the public keys on first use, keeps them, and downloads again for an unknown key id.
            options.ConfigurationManager = new ConfigurationManager<OpenIdConnectConfiguration>(
                jwksUrl,
                new JwksRetriever(),
                new HttpDocumentRetriever { RequireHttps = false }); // Internal container network.

            options.MapInboundClaims = false; // Keep the claim names from the token, such as "sub".
            options.TokenValidationParameters = new TokenValidationParameters
            {
                ValidIssuer = TokenDefaults.Issuer,
                ValidAudience = TokenDefaults.Audience,
                ValidAlgorithms = [SecurityAlgorithms.RsaSha256], // The token must not choose the algorithm.
                ClockSkew = TimeSpan.FromSeconds(30),             // The default of 5 minutes is long for a 15 minute token.
                NameClaimType = "sub",
                RoleClaimType = "role"
            };
        });

        // Every endpoint needs a token unless it says otherwise, so a forgotten one is closed, not open.
        builder.Services.AddAuthorizationBuilder()
            .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());

        return builder;
    }

    /// <summary>The id of the user who sent the request, from the verified token.</summary>
    public static Guid GetUserId(this ClaimsPrincipal user) => Guid.Parse(user.FindFirstValue("sub")!);

    private sealed class JwksRetriever : IConfigurationRetriever<OpenIdConnectConfiguration>
    {
        public async Task<OpenIdConnectConfiguration> GetConfigurationAsync(
            string address, IDocumentRetriever retriever, CancellationToken cancel)
        {
            var keys = new JsonWebKeySet(await retriever.GetDocumentAsync(address, cancel));
            var configuration = new OpenIdConnectConfiguration { JsonWebKeySet = keys };
            foreach (var key in keys.GetSigningKeys())
                configuration.SigningKeys.Add(key);
            return configuration;
        }
    }
}
