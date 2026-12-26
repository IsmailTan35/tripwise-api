using TripWise.Application.Common.Results;

namespace TripWise.Application.Features.Trips;

/// <summary>The seats of a trip. Called by <c>TripsController</c> and the assistant's <c>list_seats</c> tool.</summary>
public interface ITripSeatService
{
    /// <summary>List ordered by seat number; <c>trip.not_found</c> if the trip does not exist.</summary>
    Task<Result<IReadOnlyList<TripSeatDto>>> ListAsync(Guid tripId, TripSeatFilter filter, CancellationToken cancellationToken);
}
