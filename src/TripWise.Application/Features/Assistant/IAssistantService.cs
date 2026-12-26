using System.Text.Json;
using TripWise.Application.Common.Results;
using TripWise.Application.Features.Knowledge;
using TripWise.Application.Features.Reservations;

namespace TripWise.Application.Features.Assistant;

/// <summary>
/// The tool-calling travel assistant. Its implementation is in TripWise.AI (Microsoft Agent Framework); the Api layer sees
/// only this interface. The assistant runs with the user's identity: conversations and tools are scoped by <c>ICurrentUser</c>.
/// </summary>
public interface IAssistantService
{
    /// <summary>
    /// Processes the user's message: picks the model, runs the tool loop, records the conversation and the model calls.
    /// Failures: conversation missing or someone else's (404), model server down (503), a concurrent second message
    /// to the same conversation (409).
    /// </summary>
    Task<Result<AssistantChatResponse>> ChatAsync(AssistantChatRequest request, CancellationToken cancellationToken);

    /// <summary>The user's own conversation; someone else's conversation looks as if it does not exist (404).</summary>
    Task<Result<AssistantConversationDto>> GetConversationAsync(Guid conversationId, CancellationToken cancellationToken);
}

/// <summary>Body of <c>POST /api/assistant/chat</c>.</summary>
public sealed class AssistantChatRequest
{
    /// <summary>Id of the ongoing conversation; if empty a new conversation is opened and its id is returned in the response.</summary>
    public Guid? ConversationId { get; set; }

    public string Message { get; set; } = string.Empty;
}

/// <param name="ConversationId">Conversation id to send back with the next message.</param>
/// <param name="MessageId">Id of the assistant's answer.</param>
/// <param name="Answer">Answer text to show to the user.</param>
/// <param name="ToolCalls">Tool calls made while producing this answer, in order.</param>
/// <param name="Sources">Document sections that policy answers are based on; empty if no policy search was made.</param>
/// <param name="Routing">Which model tier was chosen and why.</param>
/// <param name="Usage">Total of the model calls made for this message.</param>
/// <param name="Guardrails">Guardrails that were triggered (e.g. <c>card_data_redacted</c>); empty if none.</param>
/// <param name="Drafts">Confirmation cards of the draft reservations created in this message; empty if there is no draft.</param>
public sealed record AssistantChatResponse(
    Guid ConversationId,
    Guid MessageId,
    string Answer,
    IReadOnlyList<AssistantToolCallDto> ToolCalls,
    IReadOnlyList<KnowledgeSource> Sources,
    AssistantRoutingDto Routing,
    AssistantUsageDto Usage,
    IReadOnlyList<string> Guardrails,
    IReadOnlyList<AssistantDraftCardDto> Drafts);

/// <summary>
/// Confirmation card: the structured form of the draft reservation created by the assistant. The UI draws the card from
/// these fields and does not parse the answer text. A draft is not a ticket: the user confirms it by sending a request with
/// the passenger details to <see cref="ConfirmPath"/>, then pays at <see cref="PaymentPath"/>.
/// </summary>
/// <param name="DraftId">Id of the draft reservation.</param>
/// <param name="Trip">Trip summary; times are in UTC.</param>
/// <param name="ExpiresAt">The last instant the seats are held (UTC). After it the draft lapses and the seats are released.</param>
/// <param name="ConfirmPath">Path to send the confirmation request to (<c>POST</c>, body: passengers).</param>
/// <param name="PaymentPath">Path to pay at after confirmation (<c>POST</c>, with the <c>Idempotency-Key</c> header).</param>
public sealed record AssistantDraftCardDto(
    Guid DraftId,
    string Pnr,
    ReservationTripDto Trip,
    IReadOnlyList<AssistantDraftSeatDto> Seats,
    decimal TotalAmount,
    string Currency,
    DateTime ExpiresAt,
    string ConfirmPath,
    string PaymentPath);

public sealed record AssistantDraftSeatDto(int SeatNumber, bool IsWindow, bool IsSingle, decimal Price);

/// <param name="Name">Tool name (e.g. <c>search_trips</c>).</param>
/// <param name="Arguments">The parameters sent by the model, as is.</param>
/// <param name="Succeeded">Whether the tool returned a result; false on a parameter error or an unknown tool.</param>
/// <param name="Summary">One-line summary of the result (e.g. "3 sefer bulundu").</param>
// JsonElement: a parsed but untyped JSON value (like "unknown" JSON in TypeScript).
public sealed record AssistantToolCallDto(string Name, JsonElement Arguments, bool Succeeded, string Summary);

/// <param name="Tier"><c>fast</c> or <c>strong</c>.</param>
/// <param name="Model">Name of the model used.</param>
/// <param name="Reason">Routing reason (rule name and a short explanation).</param>
public sealed record AssistantRoutingDto(string Tier, string Model, string Reason);

/// <param name="ModelCalls">Number of calls made to the model (each round of the tool loop is one call).</param>
/// <param name="EstimatedCost">Estimated cost computed with the configured virtual unit price.</param>
public sealed record AssistantUsageDto(int ModelCalls, int PromptTokens, int CompletionTokens, long LatencyMs, decimal EstimatedCost);

public sealed record AssistantConversationDto(
    Guid Id,
    string? Title,
    DateTime CreatedAt,
    DateTime LastMessageAt,
    IReadOnlyList<AssistantMessageDto> Messages);

/// <summary>A user or assistant message in the conversation. Tool calls are not separate messages but part of the assistant message.</summary>
/// <param name="Role"><c>user</c> or <c>assistant</c>.</param>
public sealed record AssistantMessageDto(
    Guid Id,
    int Sequence,
    string Role,
    string Content,
    DateTime CreatedAt,
    IReadOnlyList<AssistantToolCallDto> ToolCalls,
    IReadOnlyList<KnowledgeSource> Sources,
    AssistantRoutingDto? Routing,
    IReadOnlyList<string> Guardrails,
    IReadOnlyList<AssistantDraftCardDto> Drafts);
