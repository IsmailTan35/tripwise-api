using System.Diagnostics.Metrics;

namespace TripWise.Application.Common.Telemetry;

/// <summary>
/// Metrics of the outbox queue. They answer two questions: "are messages going out?" (counter and delay histogram) and
/// "is the queue backing up?" (pending count and the age of the oldest pending message).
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

    // Observable gauge: we do not push the value, the exporter asks for it at every collection. The callback is
    // synchronous and cannot go to the database; so the background job writes the latest measurement here and the gauge reads it.
    private static long _pending;
    private static long _failed;
    private static double _oldestPendingAgeSeconds;

// The gauges are not kept in fields: the Meter holds references to the instruments it creates. The static constructor
    // runs once, the first time the class is touched.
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

    /// <summary>The queue's current state; the outbox job calls it on every pass.</summary>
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
