using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TripWise.Api.Common;
using TripWise.Application.Common.Paging;
using TripWise.Application.Common.Security;
using TripWise.Application.Features.Reservations;

namespace TripWise.Api.Controllers;

/// <summary>Rezervasyonların yönetim görünümü (salt okunur).</summary>
[Route("api/admin/reservations")]
[Tags("Admin: Reservations")]
[Authorize(Policy = Policies.CompanyStaff)]
public sealed class AdminReservationsController(IReservationQueryService queries) : ApiControllerBase
{
    /// <summary>
    /// Firma yöneticisi kendi firmasının, Admin tüm firmaların (ya da <c>companyId</c> ile süzdüğü firmanın)
    /// rezervasyonlarını listeler. Firma yöneticisi başka bir firmayı isterse 403 alır.
    /// </summary>
    [HttpGet]
    [ProducesResponseType<PagedResult<ReservationDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
    public async Task<ActionResult<PagedResult<ReservationDto>>> List([FromQuery] AdminReservationListQuery query, CancellationToken cancellationToken) =>
        FromResult(await queries.ListForCompanyAsync(query, cancellationToken));
}
