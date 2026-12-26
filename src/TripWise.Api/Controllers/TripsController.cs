using Microsoft.AspNetCore.Mvc;
using TripWise.Api.Common;
using TripWise.Application.Common.Paging;
using TripWise.Application.Features.Trips;

namespace TripWise.Api.Controllers;

/// <summary>Sefer arama, sefer ayrıntısı ve koltuklar (herkese açık).</summary>
[Route("api/trips")]
[Tags("Trips")]
public sealed class TripsController(ITripSearchService trips, ITripSeatService seats) : ApiControllerBase
{
    /// <summary>
    /// Satışa açık seferleri arar; sonuçlar kalkış saatine göre sıralıdır. Şehir eşleştirme büyük/küçük harf ve
    /// aksan duyarsızdır; <c>date</c> ve <c>timeWindow</c> Europe/Istanbul saatine göre yorumlanır;
    /// <c>maxPrice</c> sınır değerini içerir.
    /// </summary>
    [HttpGet("search")]
    [ProducesResponseType<PagedResult<TripSummaryDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    public async Task<ActionResult<PagedResult<TripSummaryDto>>> Search([FromQuery] TripSearchQuery query, CancellationToken cancellationToken) =>
        Ok(await trips.SearchAsync(query, cancellationToken));

    /// <summary>Tek seferi durum ve duraklarıyla getirir.</summary>
    [HttpGet("{id:guid}")]
    [ProducesResponseType<TripDetailDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<ActionResult<TripDetailDto>> GetById(Guid id, CancellationToken cancellationToken) =>
        FromResult(await trips.GetByIdAsync(id, cancellationToken));

    /// <summary>Seferin koltuklarını numara sırasıyla listeler; cam kenarı, tekli ve yalnızca boş süzgeçleri vardır.</summary>
    [HttpGet("{id:guid}/seats")]
    [ProducesResponseType<IReadOnlyList<TripSeatDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<ActionResult<IReadOnlyList<TripSeatDto>>> ListSeats(Guid id, [FromQuery] TripSeatFilter filter, CancellationToken cancellationToken) =>
        FromResult(await seats.ListAsync(id, filter, cancellationToken));
}
