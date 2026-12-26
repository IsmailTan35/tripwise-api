using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TripWise.Api.Common;
using TripWise.Application.Common.Paging;
using TripWise.Application.Common.Security;
using TripWise.Application.Features.Payments;
using TripWise.Application.Features.Reservations;
using TripWise.Domain.Reservations;

namespace TripWise.Api.Controllers;

/// <summary>Koltuk tutma, rezervasyon, ödeme ve iptal. Tüm uç noktalar oturum sahibinin kendi rezervasyonlarıyla çalışır.</summary>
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
    /// <summary>Yanıt, daha önce saklanan yanıtın yeniden oynatılmasıysa <c>true</c> değeriyle eklenen başlık.</summary>
    public const string ReplayedHeader = "Idempotent-Replayed";

    /// <summary>
    /// Taslak rezervasyon oluşturur ve seçilen koltukları 10 dakika tutar. En fazla 5 koltuk; yolcu bilgisi bu adımda
    /// alınmaz. Koltuklardan biri alınmışsa hiçbiri tutulmaz ve 409 döner.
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

    /// <summary>Oturum sahibinin rezervasyonları, yeniden eskiye.</summary>
    [HttpGet]
    [ProducesResponseType<PagedResult<ReservationDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    public async Task<ActionResult<PagedResult<ReservationDto>>> List([FromQuery] ReservationListQuery query, CancellationToken cancellationToken) =>
        Ok(await queries.ListMineAsync(query, cancellationToken));

    /// <summary>Tek rezervasyon. Sahibi, seferin firmasının yöneticisi ya da Admin görebilir; diğerleri 404 alır.</summary>
    [HttpGet("{id:guid}")]
    [ProducesResponseType<ReservationDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<ActionResult<ReservationDto>> GetById(Guid id, CancellationToken cancellationToken) =>
        FromResult(await queries.GetByIdAsync(id, cancellationToken));

    /// <summary>
    /// Taslağı onaylar: her koltuk için yolcu bilgisi alınır ve rezervasyon ödeme bekleyen duruma geçer.
    /// Koltuk tutma süresi uzamaz.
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
    /// Rezervasyonu öder ve kesinleştirir. <c>Idempotency-Key</c> başlığı zorunludur: aynı anahtar ve aynı gövdeyle
    /// yinelenen istek ikinci tahsilat yapmaz, ilk yanıtı döner (<c>Idempotent-Replayed: true</c>). Aynı anahtar
    /// farklı gövdeyle gelirse 422; ilk istek hâlâ işleniyorsa 409 döner.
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

    /// <summary>Kesinleşmiş rezervasyon şimdi iptal edilirse uygulanacak kesinti ve iade tutarı (hiçbir şeyi değiştirmez).</summary>
    [HttpGet("{id:guid}/cancellation-quote")]
    [ProducesResponseType<RefundQuoteDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity, "application/problem+json")]
    public async Task<ActionResult<RefundQuoteDto>> CancellationQuote(Guid id, CancellationToken cancellationToken) =>
        FromResult(await reservations.GetCancellationQuoteAsync(id, cancellationToken));

    /// <summary>
    /// Rezervasyonu iptal eder ve koltukları serbest bırakır. Kesinleşmiş rezervasyonda iade, biletin ait olduğu
    /// firmanın kuralına ve kalkışa kalan süreye göre hesaplanır.
    /// </summary>
    // Gövde isteğe bağlıdır (yalnızca iptal nedeni); EmptyBodyBehavior.Allow gövdesiz POST'u kabul eder.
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
