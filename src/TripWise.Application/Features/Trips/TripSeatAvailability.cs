using System.Linq.Expressions;
using TripWise.Domain.Trips;

namespace TripWise.Application.Features.Trips;

internal static class TripSeatAvailability
{
    /// <summary>
    /// The "available right now" condition: free, or held but with an expired hold. It is the same as the domain rule
    /// <see cref="TripSeat.IsAvailableAt"/>; there on the object, here in a form that will be translated to SQL.
    /// </summary>
    // Expression<Func<...>>: not compiled code but the "tree" of the code. EF Core reads this tree and translates it to SQL;
    // had we given a plain Func (lambda), the filtering would be done in memory, not in SQL.
    public static Expression<Func<TripSeat, bool>> IsAvailableAt(DateTime utcNow) =>
        seat => seat.Status == TripSeatStatus.Available
            || (seat.Status == TripSeatStatus.Held && seat.HeldUntil <= utcNow);
}
