using TripWise.Application.Common.Results;

namespace TripWise.Application.Features.Reports;

public interface IRouteOccupancyReportService
{
    /// <summary>Occupancy per route. An Admin sees all companies (or the one they select), a CompanyAdmin only their own.</summary>
    Task<Result<IReadOnlyList<RouteOccupancyRow>>> GetAsync(RouteOccupancyQuery query, CancellationToken cancellationToken);
}
