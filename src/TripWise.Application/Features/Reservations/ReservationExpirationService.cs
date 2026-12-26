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

        // Uses the (Status, ExpiresAt) index. Oldest expiry first.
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

                // The seat is released only if it is still in THIS reservation's expired hold. After the expiry
                // someone else (or the same user with a new draft) may have held the seat again; that hold's
                // HeldUntil value is in the future and is left alone.
                if (seat.Status == TripSeatStatus.Held && seat.HeldByUserId == reservation.UserId && seat.HeldUntil <= now)
                {
                    seat.Release();
                    released++;
                }
            }

            try
            {
                // A separate SaveChanges per reservation: if one conflicts the others are unaffected.
                await db.SaveChangesAsync(cancellationToken);
                expired++;

                // The counters increase only after the write succeeds: if two job instances try to close the same
                // reservation at once, the loser falls into the catch block below and counts nothing.
                BookingMetrics.ReservationExpired();
                BookingMetrics.SeatsReleased(released, BookingMetrics.Reasons.Expired);
            }
            catch (Exception exception) when (exception is DbUpdateConcurrencyException || dbErrors.IsDeadlockVictim(exception))
            {
                // Another operation (payment, cancellation, new hold, another job instance) changed the row at the same time,
                // or we deadlocked with it and were chosen as the victim. Skipped; if still needed it is picked up again on the next pass.
                db.DetachGraph(reservation);
                LogSkipped(logger, reservation.Id);
            }
        }

        return expired;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Süre dolumu atlandı (eşzamanlı değişiklik). Rezervasyon: {ReservationId}")]
    private static partial void LogSkipped(ILogger logger, Guid reservationId);
}
