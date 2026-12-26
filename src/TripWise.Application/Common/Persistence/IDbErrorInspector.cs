namespace TripWise.Application.Common.Persistence;

/// <summary>
/// Tells the kind of a database error. The Application layer does not know SqlClient (an architecture test forbids it);
/// the answer to "is this a uniqueness violation?" is in the provider-specific error number and is read in Infrastructure.
/// </summary>
public interface IDbErrorInspector
{
    /// <summary>Unique index or constraint violation (SQL Server 2601 / 2627).</summary>
    bool IsUniqueViolation(Exception exception);

    /// <summary>The transaction was chosen as the deadlock victim (SQL Server 1205); it can be retried.</summary>
    bool IsDeadlockVictim(Exception exception);
}
