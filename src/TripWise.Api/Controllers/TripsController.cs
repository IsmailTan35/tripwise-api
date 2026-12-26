using Microsoft.AspNetCore.Mvc;
using TripWise.Api.Common;
using TripWise.Application.Common.Paging;
using TripWise.Application.Features.Trips;

namespace TripWise.Api.Controllers;

/// <summary>Trip search, trip details and seats (public).</summary>
[Route("api/trips")]
[Tags("Trips")]
public sealed class TripsController(ITripSearchService trips, ITripSeatService seats) : ApiControllerBase
{
    /// <summary>
    /// Searches trips open for sale; results are ordered by departure time. City matching is case- and
    /// accent-insensitive; <c>date</c> and <c>timeWindow</c> are interpreted in Europe/Istanbul time;
    /// <c>maxPrice</c> is inclusive.
    /// </summary>
    [HttpGet("search")]
    [ProducesResponseType<PagedResult<TripSummaryDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    public async Task<ActionResult<PagedResult<TripSummaryDto>>> Search([FromQuery] TripSearchQuery query, CancellationToken cancellationToken) =>
        Ok(await trips.SearchAsync(query, cancellationToken));

    /// <summary>Returns a single trip with its status and stops.</summary>
    [HttpGet("{id:guid}")]
    [ProducesResponseType<TripDetailDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<ActionResult<TripDetailDto>> GetById(Guid id, CancellationToken cancellationToken) =>
        FromResult(await trips.GetByIdAsync(id, cancellationToken));

    /// <summary>Lists the trip's seats in number order; has window, single and available-only filters.</summary>
    [HttpGet("{id:guid}/seats")]
    [ProducesResponseType<IReadOnlyList<TripSeatDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<ActionResult<IReadOnlyList<TripSeatDto>>> ListSeats(Guid id, [FromQuery] TripSeatFilter filter, CancellationToken cancellationToken) =>
        FromResult(await seats.ListAsync(id, filter, cancellationToken));
}
