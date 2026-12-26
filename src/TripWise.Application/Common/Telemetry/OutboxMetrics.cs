using System.Diagnostics.Metrics;

namespace TripWise.Application.Common.Telemetry;

/// <summary>
/// Outbox kuyruğunun metrikleri. İki soruyu yanıtlar: "mesajlar gidiyor mu?" (sayaç ve gecikme histogramı) ve
/// "kuyruk birikiyor mu?" (bekleyen sayısı ve en eski bekleyenin yaşı).
/// </summary>
public static class OutboxMetrics
{
    private static readonly Counter<long> MessagesCounter = TripWiseTelemetry.Meter.CreateCounter<long>(
        "tripwise.outbox.messages", "{message}", "İşlenen outbox mesajları (sonuç: sent, retried, failed).");

    private static readonly Histogram<double> DeliveryLagHistogram = TripWiseTelemetry.Meter.CreateHistogram(
        "tripwise.outbox.delivery.lag",
        "s",
        "Mesajın yazılması ile gönderilmesi arasındaki süre.",
        advice: new InstrumentAdvice<double> { HistogramBucketBoundaries = [0.5, 1, 2, 5, 10, 30, 60, 120, 300, 600, 1800, 3600] });

    // Gözlemlenebilir ölçer (observable gauge): değeri biz itmeyiz, dışa aktarıcı her toplama anında sorar. Geri
    // çağırma eşzamanlıdır ve veritabanına gidemez; bu yüzden arka plan işi son ölçümü buraya yazar, ölçer onu okur.
    private static long _pending;
    private static long _failed;
    private static double _oldestPendingAgeSeconds;

// Ölçerler alanda tutulmaz: Meter kendi oluşturduğu ölçerlere başvuruyu saklar. Statik kurucu, sınıfa ilk
    // dokunulduğunda bir kez çalışır.
    static OutboxMetrics()
    {
        TripWiseTelemetry.Meter.CreateObservableGauge(
            "tripwise.outbox.pending", () => Interlocked.Read(ref _pending), "{message}", "Gönderilmeyi bekleyen outbox mesajı sayısı.");

        TripWiseTelemetry.Meter.CreateObservableGauge(
            "tripwise.outbox.failed", () => Interlocked.Read(ref _failed), "{message}", "Kalıcı olarak başarısız (ölü mektup) outbox mesajı sayısı.");

        TripWiseTelemetry.Meter.CreateObservableGauge(
            "tripwise.outbox.oldest_pending.age", () => Volatile.Read(ref _oldestPendingAgeSeconds), "s", "En eski bekleyen mesajın yaşı.");
    }

    public static void Sent(string messageType, TimeSpan lag)
    {
        MessagesCounter.Add(1, Tags(messageType, Outcomes.Sent));
        DeliveryLagHistogram.Record(Math.Max(0, lag.TotalSeconds), new KeyValuePair<string, object?>("type", messageType));
    }

    public static void Retried(string messageType) => MessagesCounter.Add(1, Tags(messageType, Outcomes.Retried));

    public static void Failed(string messageType) => MessagesCounter.Add(1, Tags(messageType, Outcomes.Failed));

    /// <summary>Kuyruğun anlık durumu; outbox işi her turda çağırır.</summary>
    public static void ReportQueue(long pending, long failed, TimeSpan oldestPendingAge)
    {
        Interlocked.Exchange(ref _pending, pending);
        Interlocked.Exchange(ref _failed, failed);
        Volatile.Write(ref _oldestPendingAgeSeconds, Math.Max(0, oldestPendingAge.TotalSeconds));
    }

    private static KeyValuePair<string, object?>[] Tags(string messageType, string outcome) =>
        [new("type", messageType), new("outcome", outcome)];

    public static class Outcomes
    {
        public const string Sent = "sent";
        public const string Retried = "retried";
        public const string Failed = "failed";
    }
}
