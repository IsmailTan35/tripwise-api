namespace TripWise.Application.Features.Reservations;

public enum SeatLockStatus
{
    /// <summary>The lock was acquired; these seats are ours until the lease is released or expires.</summary>
    Acquired,

    /// <summary>At least one of the seats is currently held by another request.</summary>
    Busy,

    /// <summary>The lock service (Redis) could not be reached. The caller carries on, relying on the database protection.</summary>
    Unavailable,
}

/// <summary>
/// A lock that was acquired (or could not be). Used with <c>await using</c>: the lock is released when the block ends.
/// </summary>
public interface ISeatLockLease : IAsyncDisposable
{
    SeatLockStatus Status { get; }
}

/// <summary>
/// The first layer of seat holding: a short-lived lock that lets only one of the requests arriving for the same seats at
/// the same time through to the database. This lock does <b>not</b> provide correctness (it can expire, Redis can crash);
/// the final say belongs to the <c>TripSeat.RowVersion</c> check. The lock's job is to quickly reject requests that are
/// bound to lose without them ever reaching the database. Its implementation is in Infrastructure (Redis <c>SET NX PX</c>).
/// </summary>
public interface ISeatHoldLock
{
    /// <summary>Locks all of the given seats or none of them (no partial lock is left behind).</summary>
    Task<ISeatLockLease> TryAcquireAsync(Guid tripId, IReadOnlyCollection<int> seatNumbers, CancellationToken cancellationToken);
}
