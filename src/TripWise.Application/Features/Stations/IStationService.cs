using TripWise.Application.Common.Paging;
using TripWise.Application.Common.Results;

namespace TripWise.Application.Features.Stations;

public interface IStationService
{
    Task<PagedResult<StationDto>> ListAsync(StationListQuery query, CancellationToken cancellationToken);

    Task<Result<StationDto>> GetByIdAsync(Guid id, CancellationToken cancellationToken);
}
