using TripWise.Application.Common.Paging;
using TripWise.Application.Common.Results;

namespace TripWise.Application.Features.Trips;

/// <summary>Trip management. An Admin manages the trips of all companies, a CompanyAdmin only those of their own company.</summary>
public interface IAdminTripService
{
    Task<Result<PagedResult<AdminTripDto>>> ListAsync(AdminTripListQuery query, CancellationToken cancellationToken);

    Task<Result<AdminTripDto>> GetByIdAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>
    /// Schedules the trip and produces a TripSeat row for every seat of the bus. The same bus cannot be assigned to
    /// two trips at overlapping times (409).
    /// </summary>
    Task<Result<AdminTripDto>> CreateAsync(CreateTripRequest request, CancellationToken cancellationToken);

    /// <summary>Updates the departure time and the base price.</summary>
    Task<Result<AdminTripDto>> UpdateAsync(Guid id, UpdateTripRequest request, CancellationToken cancellationToken);

    /// <summary>Cancels the trip (the status becomes Cancelled; the row and the seat records remain).</summary>
    Task<Result<AdminTripDto>> CancelAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Deletes a trip with no sales, no held seats and no reservations; otherwise 409 (it must be cancelled).</summary>
    Task<Result> DeleteAsync(Guid id, CancellationToken cancellationToken);
}
