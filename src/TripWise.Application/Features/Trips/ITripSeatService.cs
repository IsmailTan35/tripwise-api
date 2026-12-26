using TripWise.Application.Common.Results;

namespace TripWise.Application.Features.Trips;

/// <summary>Bir seferin koltukları. <c>TripsController</c> ve asistanın <c>list_seats</c> aracı çağırır.</summary>
public interface ITripSeatService
{
    /// <summary>Koltuk numarasına göre sıralı liste; sefer yoksa <c>trip.not_found</c>.</summary>
    Task<Result<IReadOnlyList<TripSeatDto>>> ListAsync(Guid tripId, TripSeatFilter filter, CancellationToken cancellationToken);
}
