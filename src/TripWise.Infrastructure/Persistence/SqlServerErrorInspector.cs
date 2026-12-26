using Microsoft.Data.SqlClient;
using TripWise.Application.Common.Persistence;

namespace TripWise.Infrastructure.Persistence;

/// <summary>Reads SQL Server error numbers. EF wraps the error in a <c>DbUpdateException</c>; the actual error is the inner exception.</summary>
internal sealed class SqlServerErrorInspector : IDbErrorInspector
{
    // 2601: duplicate row in a unique index. 2627: UNIQUE/PRIMARY KEY constraint violation.
    private const int DuplicateKeyInUniqueIndex = 2601;
    private const int UniqueConstraintViolation = 2627;
    private const int DeadlockVictim = 1205;

    public bool IsUniqueViolation(Exception exception) =>
        FindSqlException(exception) is { Number: DuplicateKeyInUniqueIndex or UniqueConstraintViolation };

    public bool IsDeadlockVictim(Exception exception) => FindSqlException(exception) is { Number: DeadlockVictim };

    private static SqlException? FindSqlException(Exception? exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is SqlException sql)
            {
                return sql;
            }
        }

        return null;
    }
}
