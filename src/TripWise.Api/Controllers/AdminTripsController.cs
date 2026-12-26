using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TripWise.Api.Common;
using TripWise.Application.Common.Paging;
using TripWise.Application.Common.Security;
using TripWise.Application.Features.Trips;

namespace TripWise.Api.Controllers;

/// <summary>Trip management. A CompanyAdmin manages only the trips of their own company.</summary>
[Route("api/admin/trips")]
[Tags("Admin: Trips")]
[Authorize(Policy = Policies.CompanyStaff)]
public sealed class AdminTripsController(IAdminTripService trips) : ApiControllerBase
{
    /// <summary>Lists trips ordered by departure; filtered by company, route, bus, date range and status.</summary>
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
    /// Schedules a trip; a trip seat is generated for every seat of the bus. 409 (<c>trip.bus_overlap</c>) if the
    /// same bus has another trip at an overlapping time.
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

    /// <summary>Updates the departure time and the base price. 409 if it collides with a concurrent seat operation.</summary>
    [HttpPut("{id:guid}")]
    [ProducesResponseType<AdminTripDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity, "application/problem+json")]
    public async Task<ActionResult<AdminTripDto>> Update(Guid id, UpdateTripRequest request, CancellationToken cancellationToken) =>
        FromResult(await trips.UpdateAsync(id, request, cancellationToken));

    /// <summary>Cancels the trip. A trip with sales is not deleted, it is cancelled.</summary>
    [HttpPost("{id:guid}/cancel")]
    [ProducesResponseType<AdminTripDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity, "application/problem+json")]
    public async Task<ActionResult<AdminTripDto>> Cancel(Guid id, CancellationToken cancellationToken) =>
        FromResult(await trips.CancelAsync(id, cancellationToken));

    /// <summary>
    /// Deletes the trip. 409 (<c>trip.has_sold_seats</c>) if it has a sold or held seat or a reservation;
    /// such a trip is cancelled with <c>POST {id}/cancel</c>.
    /// </summary>
    [HttpDelete("{id:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<ActionResult> Delete(Guid id, CancellationToken cancellationToken) =>
        FromResult(await trips.DeleteAsync(id, cancellationToken));
}
