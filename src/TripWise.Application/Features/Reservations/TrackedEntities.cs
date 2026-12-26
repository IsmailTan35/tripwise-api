using Microsoft.EntityFrameworkCore;
using TripWise.Application.Common.Persistence;
using TripWise.Domain.Reservations;

namespace TripWise.Application.Features.Reservations;

internal static class TrackedEntities
{
    /// <summary>
    /// After a failed <c>SaveChanges</c>, detaches the reservation, its items and its seats from tracking.
    /// EF keeps holding the unsaved changes in memory; if they are not detached, the next <c>SaveChanges</c>
    /// made with the same <c>DbContext</c> tries to send them again.
    /// </summary>
    public static void DetachGraph(this IApplicationDbContext db, Reservation reservation)
    {
        // ToList: an item detached from tracking is also dropped by EF from the reservation's collection; a copy is
        // taken so that the collection being iterated does not change.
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
