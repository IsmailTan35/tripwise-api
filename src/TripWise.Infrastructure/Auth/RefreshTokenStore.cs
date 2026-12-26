using Microsoft.EntityFrameworkCore;
using TripWise.Domain.Identity;
using TripWise.Infrastructure.Persistence;

namespace TripWise.Infrastructure.Auth;

/// <summary>
/// Database operations for refresh tokens. State-changing operations are a single <c>UPDATE ... WHERE</c>
/// statement (ExecuteUpdate): no other request can get in between "read, decide, write".
/// </summary>
internal sealed class RefreshTokenStore(TripWiseDbContext db)
{
    public Task<RefreshToken?> FindByHashAsync(string tokenHash, CancellationToken cancellationToken) =>
        db.RefreshTokens.AsNoTracking().FirstOrDefaultAsync(t => t.TokenHash == tokenHash, cancellationToken);

    public async Task AddAsync(RefreshToken token, CancellationToken cancellationToken)
    {
        db.RefreshTokens.Add(token);
        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>
    /// Marks the token as "used" and records the token that replaces it. Updates only if it is still active;
    /// if the return value is false, the token was consumed by another request in the meantime.
    /// </summary>
    public async Task<bool> TryConsumeAsync(Guid tokenId, Guid replacedByTokenId, DateTime utcNow, CancellationToken cancellationToken)
    {
        // SQL: UPDATE RefreshTokens SET RevokedAt = @now, ReplacedByTokenId = @new WHERE Id = @id AND RevokedAt IS NULL
        // If two parallel requests arrive with the same token, only one updates the row (affected row counts are 1 and 0).
        var affected = await db.RefreshTokens
            .Where(t => t.Id == tokenId && t.RevokedAt == null)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(t => t.RevokedAt, utcNow)
                    .SetProperty(t => t.ReplacedByTokenId, replacedByTokenId),
                cancellationToken);

        return affected == 1;
    }

    /// <summary>Logout: revokes the token. There is no replacement token (ReplacedByTokenId stays empty).</summary>
    public Task<int> RevokeAsync(string tokenHash, DateTime utcNow, CancellationToken cancellationToken) =>
        db.RefreshTokens
            .Where(t => t.TokenHash == tokenHash && t.RevokedAt == null)
            .ExecuteUpdateAsync(setters => setters.SetProperty(t => t.RevokedAt, utcNow), cancellationToken);

    /// <summary>Revokes all of the user's active tokens (when reuse is detected, when the account is disabled).</summary>
    public Task<int> RevokeAllForUserAsync(Guid userId, DateTime utcNow, CancellationToken cancellationToken) =>
        db.RefreshTokens
            .Where(t => t.UserId == userId && t.RevokedAt == null)
            .ExecuteUpdateAsync(setters => setters.SetProperty(t => t.RevokedAt, utcNow), cancellationToken);

    /// <summary>
    /// Deletes expired tokens so the table does not grow without bound. Revoked but not yet expired ones
    /// stay: they are needed to detect reuse.
    /// </summary>
    public Task<int> DeleteExpiredForUserAsync(Guid userId, DateTime utcNow, CancellationToken cancellationToken) =>
        db.RefreshTokens
            .Where(t => t.UserId == userId && t.ExpiresAt <= utcNow)
            .ExecuteDeleteAsync(cancellationToken);
}
