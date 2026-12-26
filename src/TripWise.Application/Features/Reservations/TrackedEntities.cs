using Microsoft.EntityFrameworkCore;
using TripWise.Application.Common.Persistence;
using TripWise.Domain.Reservations;

namespace TripWise.Application.Features.Reservations;

internal static class TrackedEntities
{
    /// <summary>
    /// Başarısız bir <c>SaveChanges</c>'ten sonra rezervasyonu, kalemlerini ve koltuklarını izlemeden çıkarır.
    /// EF, kaydedilemeyen değişiklikleri bellekte tutmaya devam eder; çıkarılmazlarsa aynı <c>DbContext</c> ile
    /// yapılan bir sonraki <c>SaveChanges</c> onları yeniden göndermeye çalışır.
    /// </summary>
    public static void DetachGraph(this IApplicationDbContext db, Reservation reservation)
    {
        // ToList: izlemeden çıkarılan kalem, EF tarafından rezervasyonun koleksiyonundan da düşürülür; üzerinde
        // dolaşılan koleksiyon değişmesin diye kopyası alınır.
        foreach (var item in reservation.Items.ToList())
        {
            if (item.TripSeat is { } seat)
            {
                db.Entry(seat).State = EntityState.Detached;
            }

            db.Entry(item).State = EntityState.Detached;
        }

        db.Entry(reservation).State = EntityState.Detached;
    }
}
