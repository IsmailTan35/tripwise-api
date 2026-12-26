namespace TripWise.Infrastructure.Reservations;

public sealed class SeatLockOptions
{
    public const string SectionName = "SeatLock";

    /// <summary>
    /// Kilidin ömrü. Kilidi alan süreç çökerse kilit bu süre sonunda kendiliğinden düşer. Kritik bölüm (koltukları
    /// oku + tek SaveChanges) milisaniyeler sürer; değer bunun çok üstünde, kullanıcının bekleyebileceğinin altındadır.
    /// </summary>
    public int TtlSeconds { get; init; } = 15;

    /// <summary>Redis bu sürede yanıt vermezse kilit "ulaşılamıyor" sayılır ve veritabanı korumasıyla devam edilir.</summary>
    public int CommandTimeoutMilliseconds { get; init; } = 500;
}
