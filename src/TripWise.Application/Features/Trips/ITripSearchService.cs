using TripWise.Application.Common.Paging;
using TripWise.Application.Common.Results;

namespace TripWise.Application.Features.Trips;

/// <summary>
/// Trip search and trip detail. Independent of HTTP: <c>TripsController</c> and the assistant's
/// <c>search_trips</c> tool call the same service.
/// </summary>
public interface ITripSearchService
{
    /// <summary>
    /// Returns the trips open for sale (scheduled, not departed, within the 30-day horizon) ordered by departure.
    /// A past date or one beyond the horizon is not an error; an empty page is returned.
    /// </summary>
    Task<PagedResult<TripSummaryDto>> SearchAsync(TripSearchQuery query, CancellationToken cancellationToken);

    /// <summary>A single trip; past and cancelled trips are returned too (for the ticket screen), with the status field.</summary>
    Task<Result<TripDetailDto>> GetByIdAsync(Guid id, CancellationToken cancellationToken);
}
