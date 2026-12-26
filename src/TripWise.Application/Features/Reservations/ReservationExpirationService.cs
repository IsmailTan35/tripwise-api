using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using TripWise.Application.Common.Persistence;
using TripWise.Application.Common.Telemetry;
using TripWise.Domain.Reservations;
using TripWise.Domain.Trips;

namespace TripWise.Application.Features.Reservations;

internal sealed partial class ReservationExpirationService(
    IApplicationDbContext db,
    IDbErrorInspector dbErrors,
    TimeProvider timeProvider,
    ILogger<ReservationExpirationService> logger) : IReservationExpirationService
{
    public async Task<int> ExpireDueAsync(int batchSize, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(batchSize);

        var now = timeProvider.GetUtcNow().UtcDateTime;

        // (Status, ExpiresAt) indeksini kullanır. En eski süre dolumu önce.
        var due = await db.Reservations
            .Include(r => r.Items).ThenInclude(i => i.TripSeat)
            .Where(r => (r.Status == ReservationStatus.Draft || r.Status == ReservationStatus.PendingPayment) && r.ExpiresAt <= now)
            .OrderBy(r => r.ExpiresAt)
            .Take(batchSize)
            .ToListAsync(cancellationToken);

        var expired = 0;

        foreach (var reservation in due)
        {
            reservation.Expire(now);
            var released = 0;

            foreach (var item in reservation.Items)
            {
                var seat = item.TripSeat!;

                // Koltuk yalnızca hâlâ BU rezervasyonun süresi dolmuş tutmasındaysa bırakılır. Süre dolduktan sonra
                // başkası (ya da aynı kullanıcı yeni bir taslakla) koltuğu yeniden tutmuş olabilir; o tutmanın
                // HeldUntil değeri gelecektedir ve dokunulmaz.
                if (seat.Status == TripSeatStatus.Held && seat.HeldByUserId == reservation.UserId && seat.HeldUntil <= now)
                {
                    seat.Release();
                    released++;
                }
            }

            try
            {
                // Rezervasyon başına ayrı SaveChanges: biri çakışırsa diğerleri etkilenmez.
                await db.SaveChangesAsync(cancellationToken);
                expired++;

                // Sayaçlar yalnızca yazım başarılı olduktan sonra artar: aynı rezervasyonu iki iş örneği birden
                // kapatmaya çalışırsa kaybeden aşağıdaki catch bloğuna düşer ve hiçbir şey saymaz.
                BookingMetrics.ReservationExpired();
                BookingMetrics.SeatsReleased(released, BookingMetrics.Reasons.Expired);
            }
            catch (Exception exception) when (exception is DbUpdateConcurrencyException || dbErrors.IsDeadlockVictim(exception))
            {
                // Aynı anda başka bir işlem (ödeme, iptal, yeni tutma, başka bir iş örneği) satırı değiştirdi ya da
                // onunla kilitlenip kurban seçildik. Atlanır; hâlâ gerekiyorsa bir sonraki turda yeniden ele alınır.
                db.DetachGraph(reservation);
                LogSkipped(logger, reservation.Id);
            }
        }

        return expired;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Süre dolumu atlandı (eşzamanlı değişiklik). Rezervasyon: {ReservationId}")]
    private static partial void LogSkipped(ILogger logger, Guid reservationId);
}
