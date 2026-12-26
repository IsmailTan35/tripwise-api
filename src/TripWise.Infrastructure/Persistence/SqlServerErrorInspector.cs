using Microsoft.Data.SqlClient;
using TripWise.Application.Common.Persistence;

namespace TripWise.Infrastructure.Persistence;

/// <summary>SQL Server hata numaralarını okur. EF hatayı <c>DbUpdateException</c> içine sarar; asıl hata iç istisnadır.</summary>
internal sealed class SqlServerErrorInspector : IDbErrorInspector
{
    // 2601: benzersiz indekse yinelenen satır. 2627: UNIQUE/PRIMARY KEY kısıtı ihlali.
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
