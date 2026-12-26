using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TripWise.Api.Common;
using TripWise.Application.Common.Security;
using TripWise.Application.Features.Reports;

namespace TripWise.Api.Controllers;

/// <summary>Reports (company admin and admin).</summary>
[Route("api/reports")]
[Tags("Reports")]
[Authorize(Policy = Policies.CompanyStaff)]
public sealed class ReportsController(IRouteOccupancyReportService occupancy) : ApiControllerBase
{
    /// <summary>
    /// Occupancy per route: trip count, total and sold seats, occupancy rate, revenue. The data comes from the
    /// <c>usp_GetRouteOccupancyReport</c> stored procedure. A CompanyAdmin sees only their own company.
    /// </summary>
    [HttpGet("route-occupancy")]
    [ProducesResponseType<IReadOnlyList<RouteOccupancyRow>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
    public async Task<ActionResult<IReadOnlyList<RouteOccupancyRow>>> RouteOccupancy([FromQuery] RouteOccupancyQuery query, CancellationToken cancellationToken) =>
        FromResult(await occupancy.GetAsync(query, cancellationToken));
}
