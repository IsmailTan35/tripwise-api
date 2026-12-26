using TripWise.Application.Common.Paging;
using TripWise.Application.Common.Results;

namespace TripWise.Application.Features.Routes;

/// <summary>Route management. An Admin manages the routes of all companies, a CompanyAdmin only those of their own company.</summary>
public interface IRouteService
{
    Task<Result<PagedResult<RouteDto>>> ListAsync(RouteListQuery query, CancellationToken cancellationToken);

    Task<Result<RouteDetailDto>> GetByIdAsync(Guid id, CancellationToken cancellationToken);

    Task<Result<RouteDetailDto>> CreateAsync(CreateRouteRequest request, CancellationToken cancellationToken);

    Task<Result<RouteDetailDto>> UpdateAsync(Guid id, UpdateRouteRequest request, CancellationToken cancellationToken);

    /// <summary>Deletes a route that has no trips together with its stops; 409 if it has trips.</summary>
    Task<Result> DeleteAsync(Guid id, CancellationToken cancellationToken);
}
