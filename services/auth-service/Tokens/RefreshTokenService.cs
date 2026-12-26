using System.Security.Cryptography;
using System.Text;
using AuthService.Data;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;

namespace AuthService.Tokens;

/// <summary>Issues, replaces and revokes refresh tokens.</summary>
public sealed class RefreshTokenService(
    AuthDbContext db, TimeProvider clock, ILogger<RefreshTokenService> logger)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(7);

    /// <summary>Starts a new family after a successful login.</summary>
    public async Task<string> StartFamilyAsync(User user, CancellationToken cancel)
    {
        var token = Add(user.Id, familyId: Guid.CreateVersion7());
        await db.SaveChangesAsync(cancel);
        return token;
    }

    /// <summary>
    /// Replaces a token with a new one. Returns null when the token is not acceptable.
    /// A token that was already replaced means two parties hold it, so the whole family is revoked.
    /// </summary>
    public async Task<(User User, string Token)?> RotateAsync(string token, CancellationToken cancel)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancel);

        if (await FindAndLockAsync(token, cancel) is not var (user, current))
            return null;

        if (current.RevokedAt is not null)
        {
            logger.LogWarning("Refresh token reuse for user {UserId}, revoking family {FamilyId}",
                user.Id, current.FamilyId);
            await RevokeFamilyAsync(current.FamilyId, cancel);
            await transaction.CommitAsync(cancel);
            return null;
        }

        if (current.ExpiresAt <= clock.GetUtcNow())
            return null;

        current.RevokedAt = clock.GetUtcNow();
        var replacement = Add(user.Id, current.FamilyId);
        await db.SaveChangesAsync(cancel);
        await transaction.CommitAsync(cancel);
        return (user, replacement);
    }

    /// <summary>Logout: revokes the token and everything that came from the same login.</summary>
    public async Task RevokeAsync(string token, CancellationToken cancel)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancel);
        if (await FindAndLockAsync(token, cancel) is var (_, current))
            await RevokeFamilyAsync(current.FamilyId, cancel);
        await transaction.CommitAsync(cancel);
    }

    /// <summary>
    /// Locks the user's row until the transaction ends, so two requests with the same token run one after
    /// the other. The token is read only after the lock, so the second request sees what the first one did.
    /// </summary>
    private async Task<(User User, RefreshToken Token)?> FindAndLockAsync(string token, CancellationToken cancel)
    {
        var hash = Hash(token);

        var users = await db.Users
            .FromSql($"""
                SELECT u.* FROM users u
                JOIN refresh_tokens t ON t.user_id = u.id
                WHERE t.token_hash = {hash}
                FOR UPDATE OF u
                """)
            .ToListAsync(cancel);

        if (users.Count == 0)
            return null;

        return (users[0], await db.RefreshTokens.SingleAsync(t => t.TokenHash == hash, cancel));
    }

    private Task RevokeFamilyAsync(Guid familyId, CancellationToken cancel) =>
        db.RefreshTokens
            .Where(token => token.FamilyId == familyId && token.RevokedAt == null)
            .ExecuteUpdateAsync(set => set.SetProperty(token => token.RevokedAt, clock.GetUtcNow()), cancel);

    private string Add(Guid userId, Guid familyId)
    {
        var token = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        db.RefreshTokens.Add(new RefreshToken
        {
            Id = Guid.CreateVersion7(),
            UserId = userId,
            FamilyId = familyId,
            TokenHash = Hash(token),
            ExpiresAt = clock.GetUtcNow() + Lifetime
        });
        return token;
    }

    // A fast hash is enough here, unlike for passwords: 32 random bytes cannot be guessed.
    private static string Hash(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}
