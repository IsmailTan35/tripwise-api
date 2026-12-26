namespace TripWise.Infrastructure.Reservations;

public sealed class SeatLockOptions
{
    public const string SectionName = "SeatLock";

    /// <summary>
    /// Lifetime of the lock. If the process holding the lock crashes, the lock drops by itself after this time. The critical
    /// section (read the seats + a single SaveChanges) takes milliseconds; the value is well above that and below what a user would wait.
    /// </summary>
    public int TtlSeconds { get; init; } = 15;

    /// <summary>If Redis does not respond within this time, the lock counts as "unavailable" and the flow continues with the database protection.</summary>
    public int CommandTimeoutMilliseconds { get; init; } = 500;
}
