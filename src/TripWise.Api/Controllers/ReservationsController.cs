using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TripWise.Api.Common;
using TripWise.Application.Common.Paging;
using TripWise.Application.Common.Security;
using TripWise.Application.Features.Payments;
using TripWise.Application.Features.Reservations;
using TripWise.Domain.Reservations;

namespace TripWise.Api.Controllers;

/// <summary>Seat holding, reservation, payment and cancellation. All endpoints operate on the signed-in user's own reservations.</summary>
[Route("api/reservations")]
[Tags("Reservations")]
[Authorize(Policy = Policies.Authenticated)]
public sealed class ReservationsController(
    IReservationDraftService drafts,
    IReservationService reservations,
    IReservationQueryService queries,
    IPaymentService payments,
    ICurrentUser currentUser) : ApiControllerBase
{
    /// <summary>Header added with the value <c>true</c> when the response is a replay of a previously stored response.</summary>
    public const string ReplayedHeader = "Idempotent-Replayed";

    /// <summary>
    /// Creates a draft reservation and holds the selected seats for 10 minutes. At most 5 seats; passenger details are
    /// not taken at this step. If any of the seats is taken, none is held and 409 is returned.
    /// </summary>
    [HttpPost]
    [ProducesResponseType<ReservationDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity, "application/problem+json")]
    public async Task<ActionResult<ReservationDto>> Create(CreateReservationRequest request, CancellationToken cancellationToken)
    {
        var command = new CreateReservationDraftCommand(
            currentUser.RequireUserId(),
            request.TripId,
            request.SeatNumbers ?? [],
            ReservationSource.Web);

        var result = await drafts.CreateDraftAsync(command, cancellationToken);

        return result.IsSuccess
            ? CreatedAtAction(nameof(GetById), new { id = result.Value.Id }, result.Value)
            : ToProblem(result.Error);
    }

    /// <summary>The signed-in user's reservations, newest first.</summary>
    [HttpGet]
    [ProducesResponseType<PagedResult<ReservationDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    public async Task<ActionResult<PagedResult<ReservationDto>>> List([FromQuery] ReservationListQuery query, CancellationToken cancellationToken) =>
        Ok(await queries.ListMineAsync(query, cancellationToken));

    /// <summary>A single reservation. Its owner, the admin of the trip's company or Admin can see it; others get 404.</summary>
    [HttpGet("{id:guid}")]
    [ProducesResponseType<ReservationDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<ActionResult<ReservationDto>> GetById(Guid id, CancellationToken cancellationToken) =>
        FromResult(await queries.GetByIdAsync(id, cancellationToken));

    /// <summary>
    /// Confirms the draft: passenger details are taken for each seat and the reservation moves to the pending-payment state.
    /// The seat hold duration is not extended.
    /// </summary>
    [HttpPost("{id:guid}/confirm")]
    [ProducesResponseType<ReservationDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity, "application/problem+json")]
    public async Task<ActionResult<ReservationDto>> Confirm(Guid id, ConfirmReservationRequest request, CancellationToken cancellationToken) =>
        FromResult(await reservations.ConfirmAsync(id, request, cancellationToken));

    /// <summary>
    /// Pays for and confirms the reservation. The <c>Idempotency-Key</c> header is required: a request repeated with the
    /// same key and the same body does not charge a second time, it returns the first response (<c>Idempotent-Replayed: true</c>).
    /// If the same key arrives with a different body, 422; if the first request is still being processed, 409.
    /// </summary>
    [HttpPost("{id:guid}/payments")]
    [ProducesResponseType<PaymentDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status402PaymentRequired, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable, "application/problem+json")]
    public async Task<ActionResult<PaymentDto>> Pay(
        Guid id,
        [FromHeader(Name = PaymentErrors.IdempotencyHeader)] string? idempotencyKey,
        PayReservationRequest request,
        CancellationToken cancellationToken)
    {
        var outcome = await payments.PayAsync(id, idempotencyKey, request, cancellationToken);

        if (outcome.Replayed)
        {
            Response.Headers[ReplayedHeader] = "true";
        }

        return FromResult(outcome.Result);
    }

    /// <summary>The deduction and refund amount that would apply if the confirmed reservation were cancelled now (changes nothing).</summary>
    [HttpGet("{id:guid}/cancellation-quote")]
    [ProducesResponseType<RefundQuoteDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity, "application/problem+json")]
    public async Task<ActionResult<RefundQuoteDto>> CancellationQuote(Guid id, CancellationToken cancellationToken) =>
        FromResult(await reservations.GetCancellationQuoteAsync(id, cancellationToken));

    /// <summary>
    /// Cancels the reservation and releases the seats. For a confirmed reservation the refund is calculated from the
    /// rule of the company the ticket belongs to and the time remaining until departure.
    /// </summary>
    // The body is optional (only the cancellation reason); EmptyBodyBehavior.Allow accepts a bodyless POST.
    [HttpPost("{id:guid}/cancel")]
    [ProducesResponseType<ReservationCancellationDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity, "application/problem+json")]
    public async Task<ActionResult<ReservationCancellationDto>> Cancel(
        Guid id,
        [FromBody(EmptyBodyBehavior = Microsoft.AspNetCore.Mvc.ModelBinding.EmptyBodyBehavior.Allow)] CancelReservationRequest? request,
        CancellationToken cancellationToken) =>
        FromResult(await reservations.CancelAsync(id, request, cancellationToken));
}
