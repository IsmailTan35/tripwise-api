using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TripWise.Api.Common;
using TripWise.Application.Common.Paging;
using TripWise.Application.Common.Security;
using TripWise.Application.Features.Trips;

namespace TripWise.Api.Controllers;

/// <summary>Sefer yönetimi. CompanyAdmin yalnızca kendi firmasının seferlerini yönetir.</summary>
[Route("api/admin/trips")]
[Tags("Admin: Trips")]
[Authorize(Policy = Policies.CompanyStaff)]
public sealed class AdminTripsController(IAdminTripService trips) : ApiControllerBase
{
    /// <summary>Seferleri kalkışa göre sıralı listeler; firma, güzergâh, otobüs, tarih aralığı ve duruma göre süzülür.</summary>
    [HttpGet]
    [ProducesResponseType<PagedResult<AdminTripDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
    public async Task<ActionResult<PagedResult<AdminTripDto>>> List([FromQuery] AdminTripListQuery query, CancellationToken cancellationToken) =>
        FromResult(await trips.ListAsync(query, cancellationToken));

    [HttpGet("{id:guid}")]
    [ProducesResponseType<AdminTripDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<ActionResult<AdminTripDto>> GetById(Guid id, CancellationToken cancellationToken) =>
        FromResult(await trips.GetByIdAsync(id, cancellationToken));

    /// <summary>
    /// Sefer planlar; otobüsün her koltuğu için sefer koltuğu üretilir. Aynı otobüsün çakışan saatte başka seferi
    /// varsa 409 (<c>trip.bus_overlap</c>).
    /// </summary>
    [HttpPost]
    [ProducesResponseType<AdminTripDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity, "application/problem+json")]
    public async Task<ActionResult<AdminTripDto>> Create(CreateTripRequest request, CancellationToken cancellationToken)
    {
        var result = await trips.CreateAsync(request, cancellationToken);
        return result.IsSuccess ? CreatedAtAction(nameof(GetById), new { id = result.Value.Id }, result.Value) : ToProblem(result.Error);
    }

    /// <summary>Kalkış zamanını ve taban fiyatı günceller. Eşzamanlı bir koltuk işlemiyle çakışırsa 409.</summary>
    [HttpPut("{id:guid}")]
    [ProducesResponseType<AdminTripDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity, "application/problem+json")]
    public async Task<ActionResult<AdminTripDto>> Update(Guid id, UpdateTripRequest request, CancellationToken cancellationToken) =>
        FromResult(await trips.UpdateAsync(id, request, cancellationToken));

    /// <summary>Seferi iptal eder. Satışı olan sefer silinmez, iptal edilir.</summary>
    [HttpPost("{id:guid}/cancel")]
    [ProducesResponseType<AdminTripDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity, "application/problem+json")]
    public async Task<ActionResult<AdminTripDto>> Cancel(Guid id, CancellationToken cancellationToken) =>
        FromResult(await trips.CancelAsync(id, cancellationToken));

    /// <summary>
    /// Seferi siler. Satılmış ya da tutulan koltuğu veya rezervasyonu varsa 409 (<c>trip.has_sold_seats</c>);
    /// böyle bir sefer <c>POST {id}/cancel</c> ile iptal edilir.
    /// </summary>
    [HttpDelete("{id:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<ActionResult> Delete(Guid id, CancellationToken cancellationToken) =>
        FromResult(await trips.DeleteAsync(id, cancellationToken));
}
