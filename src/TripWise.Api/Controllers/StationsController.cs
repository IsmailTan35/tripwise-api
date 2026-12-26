using Microsoft.AspNetCore.Mvc;
using TripWise.Api.Common;
using TripWise.Application.Common.Paging;
using TripWise.Application.Features.Stations;

namespace TripWise.Api.Controllers;

/// <summary>Stations. The reference controller for new features: thin, only forwards to the service.</summary>
[Route("api/stations")]
[Tags("Stations")]
public sealed class StationsController(IStationService stations) : ApiControllerBase
{
    /// <summary>Lists stations; can be filtered by city and text.</summary>
    // [FromQuery]: the class's fields are bound from the query string (?city=İzmir&page=1&pageSize=20).
    // The query is validated with StationListQueryValidator before the action runs (FluentValidationFilter).
    [HttpGet]
    [ProducesResponseType<PagedResult<StationDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    public async Task<ActionResult<PagedResult<StationDto>>> List([FromQuery] StationListQuery query, CancellationToken cancellationToken) =>
        Ok(await stations.ListAsync(query, cancellationToken));

    /// <summary>Returns a single station.</summary>
    [HttpGet("{id:guid}")]
    [ProducesResponseType<StationDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<ActionResult<StationDto>> GetById(Guid id, CancellationToken cancellationToken) =>
        FromResult(await stations.GetByIdAsync(id, cancellationToken));
}
