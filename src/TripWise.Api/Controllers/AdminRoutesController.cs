using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TripWise.Api.Common;
using TripWise.Application.Common.Paging;
using TripWise.Application.Common.Security;
using TripWise.Application.Features.Routes;

namespace TripWise.Api.Controllers;

/// <summary>Güzergâh yönetimi. CompanyAdmin yalnızca kendi firmasının güzergâhlarını yönetir.</summary>
[Route("api/admin/routes")]
[Tags("Admin: Routes")]
[Authorize(Policy = Policies.CompanyStaff)]
public sealed class AdminRoutesController(IRouteService routes) : ApiControllerBase
{
    [HttpGet]
    [ProducesResponseType<PagedResult<RouteDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
    public async Task<ActionResult<PagedResult<RouteDto>>> List([FromQuery] RouteListQuery query, CancellationToken cancellationToken) =>
        FromResult(await routes.ListAsync(query, cancellationToken));

    /// <summary>Güzergâhı duraklarıyla getirir.</summary>
    [HttpGet("{id:guid}")]
    [ProducesResponseType<RouteDetailDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<ActionResult<RouteDetailDto>> GetById(Guid id, CancellationToken cancellationToken) =>
        FromResult(await routes.GetByIdAsync(id, cancellationToken));

    /// <summary>Güzergâh ekler; ilk durak kalkış, son durak varıştır.</summary>
    [HttpPost]
    [ProducesResponseType<RouteDetailDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<ActionResult<RouteDetailDto>> Create(CreateRouteRequest request, CancellationToken cancellationToken)
    {
        var result = await routes.CreateAsync(request, cancellationToken);
        return result.IsSuccess ? CreatedAtAction(nameof(GetById), new { id = result.Value.Route.Id }, result.Value) : ToProblem(result.Error);
    }

    [HttpPut("{id:guid}")]
    [ProducesResponseType<RouteDetailDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<ActionResult<RouteDetailDto>> Update(Guid id, UpdateRouteRequest request, CancellationToken cancellationToken) =>
        FromResult(await routes.UpdateAsync(id, request, cancellationToken));

    /// <summary>Seferi olmayan güzergâhı siler; seferi varsa 409 (pasife alınmalıdır).</summary>
    [HttpDelete("{id:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<ActionResult> Delete(Guid id, CancellationToken cancellationToken) =>
        FromResult(await routes.DeleteAsync(id, cancellationToken));
}
