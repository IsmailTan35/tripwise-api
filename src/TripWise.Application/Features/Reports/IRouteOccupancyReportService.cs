using TripWise.Application.Common.Results;

namespace TripWise.Application.Features.Reports;

public interface IRouteOccupancyReportService
{
    /// <summary>Güzergâh bazında doluluk. Admin tüm firmaları (ya da seçtiğini), CompanyAdmin yalnızca kendi firmasını görür.</summary>
    Task<Result<IReadOnlyList<RouteOccupancyRow>>> GetAsync(RouteOccupancyQuery query, CancellationToken cancellationToken);
}
