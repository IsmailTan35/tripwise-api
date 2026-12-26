namespace TripWise.Application.Features.Trips;

/// <summary>
/// Locks a bus's trip schedule until the current transaction ends. Used so that a second request for the same bus
/// cannot slip in between the "is there an overlapping trip?" check and the INSERT.
/// </summary>
/// <remarks>
/// Its implementation is in Infrastructure (SQL Server's <c>sp_getapplock</c> procedure). The lock locks not a row but
/// a name ("bus X's schedule"); a row lock cannot be taken for rows that do not exist yet.
/// </remarks>
public interface IBusScheduleLock
{
    /// <summary>Must be called inside an open transaction; the lock is released on commit or rollback.</summary>
    Task AcquireAsync(Guid busId, CancellationToken cancellationToken);
}
