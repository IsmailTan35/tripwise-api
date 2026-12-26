using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TripWise.Api.Common;
using TripWise.Application.Common.Security;
using TripWise.Application.Features.Reports;

namespace TripWise.Api.Controllers;

/// <summary>Raporlar (firma yöneticisi ve admin).</summary>
[Route("api/reports")]
[Tags("Reports")]
[Authorize(Policy = Policies.CompanyStaff)]
public sealed class ReportsController(IRouteOccupancyReportService occupancy) : ApiControllerBase
{
    /// <summary>
    /// Güzergâh bazında doluluk: sefer sayısı, toplam ve satılan koltuk, doluluk oranı, gelir. Veri
    /// <c>usp_GetRouteOccupancyReport</c> stored procedure'ünden gelir. CompanyAdmin yalnızca kendi firmasını görür.
    /// </summary>
    [HttpGet("route-occupancy")]
    [ProducesResponseType<IReadOnlyList<RouteOccupancyRow>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
    public async Task<ActionResult<IReadOnlyList<RouteOccupancyRow>>> RouteOccupancy([FromQuery] RouteOccupancyQuery query, CancellationToken cancellationToken) =>
        FromResult(await occupancy.GetAsync(query, cancellationToken));
}
