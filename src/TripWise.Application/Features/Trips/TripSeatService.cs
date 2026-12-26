using Microsoft.EntityFrameworkCore;
using TripWise.Application.Common.Persistence;
using TripWise.Application.Common.Results;
using TripWise.Domain.Trips;

namespace TripWise.Application.Features.Trips;

internal sealed class TripSeatService(IApplicationDbContext db, TimeProvider timeProvider) : ITripSeatService
{
    public async Task<Result<IReadOnlyList<TripSeatDto>>> ListAsync(Guid tripId, TripSeatFilter filter, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);

        var now = timeProvider.GetUtcNow().UtcDateTime;
        var seats = db.TripSeats.AsNoTracking().Where(s => s.TripId == tripId);

        if (filter.WindowOnly)
        {
            seats = seats.Where(s => s.Seat!.IsWindow);
        }

        if (filter.SingleOnly)
        {
            seats = seats.Where(s => s.Seat!.IsSingle);
        }

        if (filter.AvailableOnly)
        {
            seats = seats.Where(TripSeatAvailability.IsAvailableAt(now));
        }

        // A single query: TripSeats ⨝ Seats, only the needed columns.
        var rows = await seats
            .OrderBy(s => s.Seat!.Number)
            .Select(s => new
            {
                s.Id,
                s.SeatId,
                s.Seat!.Number,
                s.Seat.Row,
                s.Seat.Column,
                s.Seat.IsWindow,
                s.Seat.IsSingle,
                s.Status,
                s.HeldUntil,
                s.Price,
            })
            .ToListAsync(cancellationToken);

        // The filter may have eliminated every seat; a second small query to tell "no such trip" from "no suitable seat".
        if (rows.Count == 0 && !await db.Trips.AnyAsync(t => t.Id == tripId, cancellationToken))
        {
            return TripErrors.NotFound(tripId);
        }

        // A seat whose hold has expired is still written as "Held" (the cleanup job runs later); it is shown as free to the outside.
        return rows
            .Select(s => new TripSeatDto(
                s.Id,
                s.SeatId,
                s.Number,
                s.Row,
                s.Column,
                s.IsWindow,
                s.IsSingle,
                s.Status == TripSeatStatus.Held && s.HeldUntil <= now ? TripSeatStatus.Available : s.Status,
                s.Price))
            .ToList();
    }
}
