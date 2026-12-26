using Microsoft.AspNetCore.Mvc;
using TripWise.Api.Common;
using TripWise.Application.Common.Paging;
using TripWise.Application.Features.Stations;

namespace TripWise.Api.Controllers;

/// <summary>Duraklar. Yeni özellikler için örnek controller: ince, yalnızca servise iletir.</summary>
[Route("api/stations")]
[Tags("Stations")]
public sealed class StationsController(IStationService stations) : ApiControllerBase
{
    /// <summary>Durakları listeler; şehre ve metne göre süzülebilir.</summary>
    // [FromQuery]: sınıfın alanları sorgu dizgesinden bağlanır (?city=İzmir&page=1&pageSize=20).
    // Sorgu, action çalışmadan önce StationListQueryValidator ile doğrulanır (FluentValidationFilter).
    [HttpGet]
    [ProducesResponseType<PagedResult<StationDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    public async Task<ActionResult<PagedResult<StationDto>>> List([FromQuery] StationListQuery query, CancellationToken cancellationToken) =>
        Ok(await stations.ListAsync(query, cancellationToken));

    /// <summary>Tek durağı getirir.</summary>
    [HttpGet("{id:guid}")]
    [ProducesResponseType<StationDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<ActionResult<StationDto>> GetById(Guid id, CancellationToken cancellationToken) =>
        FromResult(await stations.GetByIdAsync(id, cancellationToken));
}
