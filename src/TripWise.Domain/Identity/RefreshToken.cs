using TripWise.Domain.Common;

namespace TripWise.Domain.Identity;

/// <summary>
/// Refresh token. The token's hash is stored, not the token itself; even if the database leaks the token cannot be used.
/// </summary>
public sealed class RefreshToken : Entity
{
    public required Guid UserId { get; set; }

    /// <summary>SHA-256 hash of the token (hex).</summary>
    public required string TokenHash { get; set; }

    public required DateTime ExpiresAt { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public DateTime? RevokedAt { get; set; }

    /// <summary>Id of the new token issued in its place during rotation.</summary>
    public Guid? ReplacedByTokenId { get; set; }

    public string? CreatedByIp { get; set; }

    public string? UserAgent { get; set; }

    public bool IsActiveAt(DateTime utcNow) => RevokedAt is null && ExpiresAt > utcNow;
}
