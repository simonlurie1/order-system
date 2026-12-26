using AuthService.Data;
using AuthService.Tokens;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace AuthService;

public sealed record LoginRequest(string? Email, string? Password);

public sealed record TokenResponse(string AccessToken, int ExpiresIn);

public static class AuthEndpoints
{
    public const string RefreshCookie = "refresh_token";

    // Verified when the email is unknown, so both failures take about the same time.
    private static string? _dummyHash;

    public static void MapAuthEndpoints(this WebApplication app)
    {
        app.MapPost("/auth/login", LoginAsync);
        app.MapPost("/auth/refresh", RefreshAsync);
        app.MapPost("/auth/logout", LogoutAsync);
        app.MapGet("/.well-known/jwks.json", (SigningKey key) => key.PublicKeySet);
    }

    private static async Task<Results<Ok<TokenResponse>, UnauthorizedHttpResult>> LoginAsync(
        LoginRequest request, HttpResponse response, AuthDbContext db, IPasswordHasher<User> hasher,
        AccessTokenIssuer accessTokens, RefreshTokenService refreshTokens, CancellationToken cancel)
    {
        var email = (request.Email ?? "").Trim().ToLowerInvariant();
        var user = await db.Users.SingleOrDefaultAsync(u => u.Email == email, cancel);

        _dummyHash ??= hasher.HashPassword(null!, Guid.NewGuid().ToString());
        var check = hasher.VerifyHashedPassword(user!, user?.PasswordHash ?? _dummyHash, request.Password ?? "");

        // One answer for both failures: do not reveal which emails exist.
        if (user is null || check == PasswordVerificationResult.Failed)
            return TypedResults.Unauthorized();

        var accessToken = accessTokens.Create(user);
        SetRefreshCookie(response, await refreshTokens.StartFamilyAsync(user, cancel));
        return TypedResults.Ok(ToResponse(accessToken));
    }

    private static async Task<Results<Ok<TokenResponse>, UnauthorizedHttpResult>> RefreshAsync(
        HttpRequest request, HttpResponse response, AccessTokenIssuer accessTokens,
        RefreshTokenService refreshTokens, CancellationToken cancel)
    {
        if (request.Cookies[RefreshCookie] is not { Length: > 0 } token
            || await refreshTokens.RotateAsync(token, cancel) is not var (user, replacement))
        {
            return TypedResults.Unauthorized();
        }

        SetRefreshCookie(response, replacement);
        return TypedResults.Ok(ToResponse(accessTokens.Create(user)));
    }

    private static async Task<NoContent> LogoutAsync(
        HttpRequest request, HttpResponse response, RefreshTokenService refreshTokens, CancellationToken cancel)
    {
        if (request.Cookies[RefreshCookie] is { Length: > 0 } token)
            await refreshTokens.RevokeAsync(token, cancel);

        response.Cookies.Delete(RefreshCookie, CookieOptions());
        return TypedResults.NoContent();
    }

    private static TokenResponse ToResponse(string accessToken) =>
        new(accessToken, (int)AccessTokenIssuer.Lifetime.TotalSeconds);

    private static void SetRefreshCookie(HttpResponse response, string token)
    {
        var options = CookieOptions();
        options.MaxAge = RefreshTokenService.Lifetime;
        response.Cookies.Append(RefreshCookie, token, options);
    }

    private static CookieOptions CookieOptions() => new()
    {
        HttpOnly = true,                 // JavaScript cannot read it.
        Secure = true,                   // Sent over HTTPS only. Browsers make an exception for localhost.
        SameSite = SameSiteMode.Strict,  // Other sites cannot make the browser send it.
        Path = "/auth"                   // Not sent with any other request.
    };
}
