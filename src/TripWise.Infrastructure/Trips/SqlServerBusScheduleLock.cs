using Microsoft.EntityFrameworkCore;
using TripWise.Application.Features.Trips;
using TripWise.Infrastructure.Persistence;

namespace TripWise.Infrastructure.Trips;

/// <summary>
/// Application lock with <c>sp_getapplock</c>: a name is locked in SQL Server's lock manager instead of a row.
/// Because <c>@LockOwner = 'Transaction'</c>, the lock is released automatically when the transaction commits
/// or rolls back; no forgotten lock is left behind.
/// </summary>
internal sealed class SqlServerBusScheduleLock(TripWiseDbContext db) : IBusScheduleLock
{
    private const int TimeoutMilliseconds = 10_000;

    public async Task AcquireAsync(Guid busId, CancellationToken cancellationToken)
    {
        var resource = $"tripwise:bus-schedule:{busId:N}";

        // sp_getapplock reports failure by return code, not by exception (negative = lock not acquired);
        // so the code is checked and turned into an error with THROW. Values ({resource}) are sent as parameters.
        await db.Database.ExecuteSqlAsync(
            $"""
            DECLARE @result int;
            EXEC @result = sp_getapplock @Resource = {resource}, @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = {TimeoutMilliseconds};
            IF @result < 0 THROW 51000, 'Otobüs takvimi kilidi alınamadı.', 1;
            """,
            cancellationToken);
    }
}
