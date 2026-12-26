using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TripWise.Api.Common;
using TripWise.Application.Common.Security;
using TripWise.Application.Features.Assistant;
using TripWise.Application.Features.Reservations;

namespace TripWise.Api.Controllers;

/// <summary>Tool-calling travel assistant: searches trips, lists free seats, answers company rules with cited sources.</summary>
[Route("api/assistant")]
[Tags("Assistant")]
[Authorize(Policy = Policies.Authenticated)]
public sealed class AssistantController(IAssistantService assistant, IAssistantDraftService drafts) : ApiControllerBase
{
    /// <summary>
    /// Sends a message to the assistant. If <c>conversationId</c> is empty a new conversation is started. Besides the
    /// answer text, the response contains the tool calls made, the sources for policy answers and the selected model tier.
    /// At most, the assistant creates a draft reservation (the <c>drafts</c> confirmation card in the response); it
    /// cannot take payment or confirm the reservation.
    /// </summary>
    [HttpPost("chat")]
    [ProducesResponseType<AssistantChatResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable, "application/problem+json")]
    public async Task<ActionResult<AssistantChatResponse>> Chat(AssistantChatRequest request, CancellationToken cancellationToken) =>
        FromResult(await assistant.ChatAsync(request, cancellationToken));

    /// <summary>Returns the user's own conversation with its messages; someone else's conversation returns 404.</summary>
    [HttpGet("conversations/{id:guid}")]
    [ProducesResponseType<AssistantConversationDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<ActionResult<AssistantConversationDto>> GetConversation(Guid id, CancellationToken cancellationToken) =>
        FromResult(await assistant.GetConversationAsync(id, cancellationToken));

    /// <summary>
    /// Confirms the draft prepared by the assistant: passenger details are taken for each seat and the reservation
    /// moves to the pending-payment state. Only the user takes this step; the assistant has no such tool. Payment is made
    /// separately with <c>POST /api/reservations/{id}/payments</c>. Returns 404 if the draft belongs to someone else or
    /// was not created by the assistant.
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
