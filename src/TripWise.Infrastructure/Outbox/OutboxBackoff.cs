namespace TripWise.Infrastructure.Outbox;

internal static class OutboxBackoff
{
    /// <summary>
    /// Üstel bekleme (exponential backoff): <paramref name="attempt"/>. başarısız denemeden sonra
    /// <c>taban × 2^(deneme-1)</c> kadar beklenir, üst sınırı aşmaz. Varsayılanlarla: 10 sn, 20 sn, 40 sn, 80 sn,
    /// 160 sn, 320 sn, 640 sn. Sabit aralıkla denemek, düşmüş bir sunucuyu ayağa kalkarken yeniden boğar; aralığı
    /// büyütmek ona nefes aldırır ve kısa kesintiler yine de hızlı atlatılır.
    /// </summary>
    public static TimeSpan DelayAfter(int attempt, TimeSpan baseDelay, TimeSpan maxDelay)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(attempt, 1);

        // Üs sınırlanır: 2^60 ile çarpmak TimeSpan'ı taşırır.
        var factor = Math.Pow(2, Math.Min(attempt - 1, 30));
        var delay = baseDelay.TotalMilliseconds * factor;

        return delay >= maxDelay.TotalMilliseconds ? maxDelay : TimeSpan.FromMilliseconds(delay);
    }
}
