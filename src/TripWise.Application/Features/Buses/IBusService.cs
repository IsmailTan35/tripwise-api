using TripWise.Application.Common.Paging;
using TripWise.Application.Common.Results;

namespace TripWise.Application.Features.Buses;

/// <summary>Bus management. An Admin manages the buses of all companies, a CompanyAdmin only those of their own company.</summary>
public interface IBusService
{
    Task<Result<PagedResult<BusDto>>> ListAsync(BusListQuery query, CancellationToken cancellationToken);

    Task<Result<BusDto>> GetByIdAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Adds the bus; generates its seats according to the layout.</summary>
    Task<Result<BusDto>> CreateAsync(CreateBusRequest request, CancellationToken cancellationToken);

    Task<Result<BusDto>> UpdateAsync(Guid id, UpdateBusRequest request, CancellationToken cancellationToken);

    /// <summary>Deletes a bus that has no trips together with its seats; 409 if it has trips.</summary>
    Task<Result> DeleteAsync(Guid id, CancellationToken cancellationToken);
}
