using System.Diagnostics.Metrics;

namespace TripWise.Application.Common.Telemetry;

/// <summary>
/// Business metrics of the reservation and payment flow. All are on <see cref="TripWiseTelemetry.Meter"/> and are
/// exported over OTLP. Counters only increase; on the dashboard they are read as "per second" with <c>rate(...)</c>.
/// </summary>
/// <remarks>
/// Tag values come from a small, fixed set. Unbounded values such as a user or reservation id are never used
/// as tags: each distinct value opens a separate time series (cardinality explosion).
/// </remarks>
public static class BookingMetrics
{
    private static readonly Counter<long> SeatsHeldCounter = TripWiseTelemetry.Meter.CreateCounter<long>(
        "tripwise.seats.held", "{seat}", "Tutulan koltuk sayısı.");

    private static readonly Counter<long> SeatsReleasedCounter = TripWiseTelemetry.Meter.CreateCounter<long>(
        "tripwise.seats.released", "{seat}", "Bırakılan koltuk sayısı (neden: expired, cancelled).");

    private static readonly Counter<long> HoldConflictsCounter = TripWiseTelemetry.Meter.CreateCounter<long>(
        "tripwise.seat_holds.conflicts", "{conflict}", "Koltuk tutmada eşzamanlılık çakışması (neden: lock_busy, seat_unavailable, row_version).");

    private static readonly Counter<long> ReservationsExpiredCounter = TripWiseTelemetry.Meter.CreateCounter<long>(
        "tripwise.reservations.expired", "{reservation}", "Süresi dolduğu için kapatılan rezervasyon sayısı.");

    private static readonly Counter<long> PaymentsCounter = TripWiseTelemetry.Meter.CreateCounter<long>(
        "tripwise.payments", "{payment}", "Ödeme denemeleri (sonuç: succeeded, declined, timeout, compensated, rejected, error).");

    private static readonly Counter<long> IdempotentReplaysCounter = TripWiseTelemetry.Meter.CreateCounter<long>(
        "tripwise.payments.idempotent_replays", "{replay}", "Saklanan yanıtın yeniden oynatıldığı ödeme istekleri.");

    private static readonly Histogram<double> GatewayDurationHistogram = TripWiseTelemetry.Meter.CreateHistogram(
        "tripwise.payments.gateway.duration",
        "s",
        "Ödeme sağlayıcısı çağrısının süresi.",
        advice: new InstrumentAdvice<double> { HistogramBucketBoundaries = [0.05, 0.1, 0.25, 0.5, 1, 2, 5, 10, 30] });

    public static void SeatsHeld(int count, string source) =>
        SeatsHeldCounter.Add(count, new KeyValuePair<string, object?>("source", source));

    public static void SeatsReleased(int count, string reason)
    {
        if (count > 0)
        {
            SeatsReleasedCounter.Add(count, new KeyValuePair<string, object?>("reason", reason));
        }
    }

    public static void HoldConflict(string reason) =>
        HoldConflictsCounter.Add(1, new KeyValuePair<string, object?>("reason", reason));

    public static void ReservationExpired() => ReservationsExpiredCounter.Add(1);

    public static void Payment(string outcome) =>
        PaymentsCounter.Add(1, new KeyValuePair<string, object?>("outcome", outcome));

    public static void IdempotentReplay() => IdempotentReplaysCounter.Add(1);

    public static void GatewayCall(TimeSpan duration, string outcome) =>
        GatewayDurationHistogram.Record(duration.TotalSeconds, new KeyValuePair<string, object?>("outcome", outcome));

    /// <summary>Tag values; the dashboard queries and the tests use the same constants.</summary>
    public static class Reasons
    {
        public const string Expired = "expired";
        public const string Cancelled = "cancelled";

        /// <summary>The Redis lock was held by another request; the database was never reached.</summary>
        public const string LockBusy = "lock_busy";

        /// <summary>The seat was already held or sold when it was read.</summary>
        public const string SeatUnavailable = "seat_unavailable";

        /// <summary>The seat changed after it was read: <c>RowVersion</c> did not match (optimistic concurrency at work).</summary>
        public const string RowVersion = "row_version";
    }

    public static class PaymentOutcomes
    {
        public const string Succeeded = "succeeded";
        public const string Declined = "declined";
        public const string Timeout = "timeout";

        /// <summary>The charge succeeded but the sale could not be written; the charge was refunded (compensation).</summary>
        public const string Compensated = "compensated";

        /// <summary>Rejected before charging (expired, operation in progress, key reused...).</summary>
        public const string Rejected = "rejected";

        public const string Error = "error";
    }
}
