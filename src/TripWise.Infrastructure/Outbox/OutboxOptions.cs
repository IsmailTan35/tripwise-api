namespace TripWise.Infrastructure.Outbox;

/// <summary>Outbox işinin ayarları (<c>Jobs:Outbox</c>). Süreler <c>hh:mm:ss</c> biçimindedir.</summary>
public sealed class OutboxOptions
{
    public const string SectionName = "Jobs:Outbox";

    public bool Enabled { get; init; } = true;

    /// <summary>Kuyruğa bakma aralığı. Bir e-postanın en geç bu kadar gecikmeyle yola çıkması demektir.</summary>
    public TimeSpan Interval { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>Bir turda alınan en çok mesaj.</summary>
    public int BatchSize { get; init; } = 10;

    /// <summary>
    /// Kira süresi: işleyici bir mesajı aldığında mesaj bu süre boyunca başka işleyicilere görünmez. İşleyici çökerse
    /// mesaj süre sonunda kendiliğinden yeniden görünür olur. <c>BatchSize × Smtp:TimeoutMilliseconds</c> değerinden
    /// uzun olmalıdır; yoksa yavaş bir turda kira dolar ve aynı mesaj ikinci kez gönderilir.
    /// </summary>
    public TimeSpan Lease { get; init; } = TimeSpan.FromMinutes(2);

    /// <summary>Bu kadar denemeden sonra hâlâ gönderilemeyen mesaj kalıcı olarak başarısız işaretlenir.</summary>
    public int MaxAttempts { get; init; } = 8;

    /// <summary>İlk yeniden denemeden önceki bekleme; her denemede ikiye katlanır (üstel bekleme).</summary>
    public TimeSpan RetryBaseDelay { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>Beklemenin üst sınırı.</summary>
    public TimeSpan RetryMaxDelay { get; init; } = TimeSpan.FromMinutes(15);
}
