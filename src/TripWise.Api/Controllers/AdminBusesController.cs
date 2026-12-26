using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TripWise.Api.Common;
using TripWise.Application.Common.Paging;
using TripWise.Application.Common.Security;
using TripWise.Application.Features.Buses;

namespace TripWise.Api.Controllers;

/// <summary>Bus management. A CompanyAdmin manages only the buses of their own company.</summary>
[Route("api/admin/buses")]
[Tags("Admin: Buses")]
[Authorize(Policy = Policies.CompanyStaff)]
public sealed class AdminBusesController(IBusService buses) : ApiControllerBase
{
    [HttpGet]
    [ProducesResponseType<PagedResult<BusDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
    public async Task<ActionResult<PagedResult<BusDto>>> List([FromQuery] BusListQuery query, CancellationToken cancellationToken) =>
        FromResult(await buses.ListAsync(query, cancellationToken));

    [HttpGet("{id:guid}")]
    [ProducesResponseType<BusDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<ActionResult<BusDto>> GetById(Guid id, CancellationToken cancellationToken) =>
        FromResult(await buses.GetByIdAsync(id, cancellationToken));

    /// <summary>Adds a bus; seats are generated from the layout and the row count.</summary>
    [HttpPost]
    [ProducesResponseType<BusDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<ActionResult<BusDto>> Create(CreateBusRequest request, CancellationToken cancellationToken)
    {
        var result = await buses.CreateAsync(request, cancellationToken);
        return result.IsSuccess ? CreatedAtAction(nameof(GetById), new { id = result.Value.Id }, result.Value) : ToProblem(result.Error);
    }

    [HttpPut("{id:guid}")]
    [ProducesResponseType<BusDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<ActionResult<BusDto>> Update(Guid id, UpdateBusRequest request, CancellationToken cancellationToken) =>
        FromResult(await buses.UpdateAsync(id, request, cancellationToken));

    /// <summary>Deletes a bus that has no trips; 409 if it has trips (it must be deactivated instead).</summary>
    [HttpDelete("{id:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<ActionResult> Delete(Guid id, CancellationToken cancellationToken) =>
        FromResult(await buses.DeleteAsync(id, cancellationToken));
}
