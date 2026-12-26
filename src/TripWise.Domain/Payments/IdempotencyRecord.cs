using TripWise.Domain.Common;

namespace TripWise.Domain.Payments;

/// <summary>
/// Idempotency-Key başlığıyla gelen isteğin kaydı. (UserId, Key) benzersizdir: aynı anahtar ikinci kez
/// gelirse işlem yeniden yapılmaz, saklanan yanıt döner. İstek özeti farklıysa anahtar yanlış kullanılmıştır.
/// </summary>
public sealed class IdempotencyRecord : Entity
{
    public required Guid UserId { get; set; }

    public required string Key { get; set; }

    /// <summary>İstek gövdesinin SHA-256 özeti (hex).</summary>
    public required string RequestHash { get; set; }

    public required string RequestPath { get; set; }

    /// <summary>İşlem bitene kadar boştur; boşken gelen ikinci istek "işlem sürüyor" anlamına gelir.</summary>
    public int? ResponseStatusCode { get; set; }

    public string? ResponseBody { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public DateTime? CompletedAt { get; set; }
}
