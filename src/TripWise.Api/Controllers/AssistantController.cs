using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TripWise.Api.Common;
using TripWise.Application.Common.Security;
using TripWise.Application.Features.Assistant;
using TripWise.Application.Features.Reservations;

namespace TripWise.Api.Controllers;

/// <summary>Araç çağıran seyahat asistanı: sefer arar, boş koltukları listeler, firma kurallarını kaynak göstererek cevaplar.</summary>
[Route("api/assistant")]
[Tags("Assistant")]
[Authorize(Policy = Policies.Authenticated)]
public sealed class AssistantController(IAssistantService assistant, IAssistantDraftService drafts) : ApiControllerBase
{
    /// <summary>
    /// Asistana mesaj gönderir. <c>conversationId</c> boşsa yeni konuşma açılır. Yanıt, cevap metninin yanında
    /// yapılan araç çağrılarını, politika cevaplarında kaynakları ve seçilen model katmanını içerir.
    /// Asistan en fazla taslak rezervasyon oluşturur (yanıttaki <c>drafts</c> onay kartı); ödeme alamaz ve
    /// rezervasyonu kesinleştiremez.
    /// </summary>
    [HttpPost("chat")]
    [ProducesResponseType<AssistantChatResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable, "application/problem+json")]
    public async Task<ActionResult<AssistantChatResponse>> Chat(AssistantChatRequest request, CancellationToken cancellationToken) =>
        FromResult(await assistant.ChatAsync(request, cancellationToken));

    /// <summary>Kullanıcının kendi konuşmasını mesajlarıyla getirir; başkasının konuşması 404 döner.</summary>
    [HttpGet("conversations/{id:guid}")]
    [ProducesResponseType<AssistantConversationDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<ActionResult<AssistantConversationDto>> GetConversation(Guid id, CancellationToken cancellationToken) =>
        FromResult(await assistant.GetConversationAsync(id, cancellationToken));

    /// <summary>
    /// Asistanın hazırladığı taslağı onaylar: her koltuk için yolcu bilgisi alınır ve rezervasyon ödeme bekleyen
    /// duruma geçer. Bu adımı yalnızca kullanıcı atar; asistanın böyle bir aracı yoktur. Ödeme ayrıca
    /// <c>POST /api/reservations/{id}/payments</c> ile yapılır. Taslak başkasınınsa ya da asistan tarafından
    /// oluşturulmadıysa 404 döner.
    /// </summary>
    [HttpPost("drafts/{id:guid}/confirm")]
    [ProducesResponseType<ReservationDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity, "application/problem+json")]
    public async Task<ActionResult<ReservationDto>> ConfirmDraft(Guid id, ConfirmReservationRequest request, CancellationToken cancellationToken) =>
        FromResult(await drafts.ConfirmAsync(id, request, cancellationToken));
}
