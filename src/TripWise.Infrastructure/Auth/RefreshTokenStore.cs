using Microsoft.EntityFrameworkCore;
using TripWise.Domain.Identity;
using TripWise.Infrastructure.Persistence;

namespace TripWise.Infrastructure.Auth;

/// <summary>
/// Yenileme belirteçlerinin veritabanı işlemleri. Durum değiştiren işlemler tek bir <c>UPDATE ... WHERE</c>
/// cümlesidir (ExecuteUpdate): "oku, karar ver, yaz" arasına başka bir istek giremez.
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
    /// Belirteci "kullanıldı" olarak işaretler ve yerine geçen belirteci kaydeder. Yalnızca hâlâ etkinse
    /// günceller; dönen değer false ise belirteç bu arada başka bir istek tarafından tüketilmiştir.
    /// </summary>
    public async Task<bool> TryConsumeAsync(Guid tokenId, Guid replacedByTokenId, DateTime utcNow, CancellationToken cancellationToken)
    {
        // SQL: UPDATE RefreshTokens SET RevokedAt = @now, ReplacedByTokenId = @new WHERE Id = @id AND RevokedAt IS NULL
        // Aynı belirteçle iki paralel istek gelirse satırı yalnızca biri günceller (etkilenen satır sayısı 1 ve 0).
        var affected = await db.RefreshTokens
            .Where(t => t.Id == tokenId && t.RevokedAt == null)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(t => t.RevokedAt, utcNow)
                    .SetProperty(t => t.ReplacedByTokenId, replacedByTokenId),
                cancellationToken);

        return affected == 1;
    }

    /// <summary>Çıkış: belirteci iptal eder. Yerine geçen belirteç yoktur (ReplacedByTokenId boş kalır).</summary>
    public Task<int> RevokeAsync(string tokenHash, DateTime utcNow, CancellationToken cancellationToken) =>
        db.RefreshTokens
            .Where(t => t.TokenHash == tokenHash && t.RevokedAt == null)
            .ExecuteUpdateAsync(setters => setters.SetProperty(t => t.RevokedAt, utcNow), cancellationToken);

    /// <summary>Kullanıcının tüm etkin belirteçlerini iptal eder (yeniden kullanım saptandığında, hesap kapatıldığında).</summary>
    public Task<int> RevokeAllForUserAsync(Guid userId, DateTime utcNow, CancellationToken cancellationToken) =>
        db.RefreshTokens
            .Where(t => t.UserId == userId && t.RevokedAt == null)
            .ExecuteUpdateAsync(setters => setters.SetProperty(t => t.RevokedAt, utcNow), cancellationToken);

    /// <summary>
    /// Süresi dolmuş belirteçleri siler; tablo sınırsız büyümesin. İptal edilmiş ama süresi dolmamış olanlar
    /// kalır: yeniden kullanımı saptamak için onlara ihtiyaç var.
    /// </summary>
    public Task<int> DeleteExpiredForUserAsync(Guid userId, DateTime utcNow, CancellationToken cancellationToken) =>
        db.RefreshTokens
            .Where(t => t.UserId == userId && t.ExpiresAt <= utcNow)
            .ExecuteDeleteAsync(cancellationToken);
}
