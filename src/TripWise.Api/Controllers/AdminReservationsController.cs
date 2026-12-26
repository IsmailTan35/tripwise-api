using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TripWise.Api.Common;
using TripWise.Application.Common.Paging;
using TripWise.Application.Common.Security;
using TripWise.Application.Features.Reservations;

namespace TripWise.Api.Controllers;

/// <summary>Management view of reservations (read-only).</summary>
[Route("api/admin/reservations")]
[Tags("Admin: Reservations")]
[Authorize(Policy = Policies.CompanyStaff)]
public sealed class AdminReservationsController(IReservationQueryService queries) : ApiControllerBase
{
    /// <summary>
    /// A company admin lists the reservations of their own company, Admin those of all companies (or of the company
    /// filtered with <c>companyId</c>). A company admin asking for another company gets 403.
    /// </summary>
    [HttpGet]
    [ProducesResponseType<PagedResult<ReservationDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
    public async Task<ActionResult<PagedResult<ReservationDto>>> List([FromQuery] AdminReservationListQuery query, CancellationToken cancellationToken) =>
        FromResult(await queries.ListForCompanyAsync(query, cancellationToken));
}
