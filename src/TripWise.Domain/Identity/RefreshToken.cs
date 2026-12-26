using TripWise.Domain.Common;

namespace TripWise.Domain.Identity;

/// <summary>
/// Yenileme belirteci. Belirtecin kendisi değil özeti saklanır; veritabanı sızsa bile belirteç kullanılamaz.
/// </summary>
public sealed class RefreshToken : Entity
{
    public required Guid UserId { get; set; }

    /// <summary>Belirtecin SHA-256 özeti (hex).</summary>
    public required string TokenHash { get; set; }

    public required DateTime ExpiresAt { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public DateTime? RevokedAt { get; set; }

    /// <summary>Döndürme (rotation) sırasında yerine verilen yeni belirtecin kimliği.</summary>
    public Guid? ReplacedByTokenId { get; set; }

    public string? CreatedByIp { get; set; }

    public string? UserAgent { get; set; }

    public bool IsActiveAt(DateTime utcNow) => RevokedAt is null && ExpiresAt > utcNow;
}
