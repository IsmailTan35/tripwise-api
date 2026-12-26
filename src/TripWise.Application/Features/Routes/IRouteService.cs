using TripWise.Application.Common.Paging;
using TripWise.Application.Common.Results;

namespace TripWise.Application.Features.Routes;

/// <summary>Güzergâh yönetimi. Admin tüm firmaların, CompanyAdmin yalnızca kendi firmasının güzergâhlarını yönetir.</summary>
public interface IRouteService
{
    Task<Result<PagedResult<RouteDto>>> ListAsync(RouteListQuery query, CancellationToken cancellationToken);

    Task<Result<RouteDetailDto>> GetByIdAsync(Guid id, CancellationToken cancellationToken);

    Task<Result<RouteDetailDto>> CreateAsync(CreateRouteRequest request, CancellationToken cancellationToken);

    Task<Result<RouteDetailDto>> UpdateAsync(Guid id, UpdateRouteRequest request, CancellationToken cancellationToken);

    /// <summary>Seferi olmayan güzergâhı duraklarıyla siler; seferi varsa 409.</summary>
    Task<Result> DeleteAsync(Guid id, CancellationToken cancellationToken);
}
