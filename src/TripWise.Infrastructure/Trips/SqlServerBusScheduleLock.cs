using Microsoft.EntityFrameworkCore;
using TripWise.Application.Features.Trips;
using TripWise.Infrastructure.Persistence;

namespace TripWise.Infrastructure.Trips;

/// <summary>
/// <c>sp_getapplock</c> ile uygulama kilidi: SQL Server'ın kilit yöneticisinde bir satır yerine bir ad kilitlenir.
/// <c>@LockOwner = 'Transaction'</c> olduğu için kilit, transaction commit ya da rollback olunca kendiliğinden
/// bırakılır; unutulan kilit kalmaz.
/// </summary>
internal sealed class SqlServerBusScheduleLock(TripWiseDbContext db) : IBusScheduleLock
{
    private const int TimeoutMilliseconds = 10_000;

    public async Task AcquireAsync(Guid busId, CancellationToken cancellationToken)
    {
        var resource = $"tripwise:bus-schedule:{busId:N}";

        // sp_getapplock başarısızlığı exception ile değil dönüş koduyla bildirir (negatif = kilit alınamadı);
        // bu yüzden kod denetlenip THROW ile hataya çevrilir. Değerler ({resource}) parametre olarak gider.
        await db.Database.ExecuteSqlAsync(
            $"""
            DECLARE @result int;
            EXEC @result = sp_getapplock @Resource = {resource}, @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = {TimeoutMilliseconds};
            IF @result < 0 THROW 51000, 'Otobüs takvimi kilidi alınamadı.', 1;
            """,
            cancellationToken);
    }
}
