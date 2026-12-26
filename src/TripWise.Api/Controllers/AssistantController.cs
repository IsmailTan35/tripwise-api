using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TripWise.Api.Common;
using TripWise.Application.Common.Security;
using TripWise.Application.Features.Assistant;

namespace TripWise.Api.Controllers;

/// <summary>Araç çağıran seyahat asistanı: sefer arar, boş koltukları listeler, firma kurallarını kaynak göstererek cevaplar.</summary>
[Route("api/assistant")]
[Tags("Assistant")]
[Authorize(Policy = Policies.Authenticated)]
public sealed class AssistantController(IAssistantService assistant) : ApiControllerBase
{
    /// <summary>
    /// Asistana mesaj gönderir. <c>conversationId</c> boşsa yeni konuşma açılır. Yanıt, cevap metninin yanında
    /// yapılan araç çağrılarını, politika cevaplarında kaynakları ve seçilen model katmanını içerir.
    /// Asistan ödeme alamaz ve rezervasyonu kesinleştiremez.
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
}
