using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.AI;
using TripWise.AI.Assistant.Tools;
using TripWise.Application.Features.Assistant;
using TripWise.Application.Features.Knowledge;
using TripWise.Domain.Assistant;

namespace TripWise.AI.Assistant;

/// <summary>
/// Translation between the conversation rows in the database (<see cref="AssistantMessage"/>), the model's message format
/// (<see cref="ChatMessage"/>) and the format the API returns.
/// </summary>
/// <remarks>
/// Storage layout: the user message is one row; each tool call is one row (parameters + result,
/// <c>ToolPayload</c>); the assistant's answer is one row (<c>Metadata</c>: tier, model, sources, guardrails).
/// </remarks>
internal static class ConversationHistory
{
    private const string PolicyResultStub =
        """{"note":"Önceki turda yapılan politika aramasının sonucu geçmişe alınmadı. Gerekirse search_policies ile yeniden ara."}""";

    private static readonly JsonSerializerOptions Json = new(ToolOutput.JsonOptions)
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>
    /// Converts the last <paramref name="maxTurns"/> user turns into the messages to be read back to the model. The window always starts
    /// with a user message; a tool call and its result are never split apart (if they are, the model server rejects the request).
    /// </summary>
    public static List<ChatMessage> ToChatMessages(IReadOnlyList<AssistantMessage> rows, int maxTurns)
    {
        var userRows = rows.Where(row => row.Role == AssistantMessageRole.User).ToList();
        var firstSequence = userRows.Count > maxTurns ? userRows[^maxTurns].Sequence : int.MinValue;
        var messages = new List<ChatMessage>();

        foreach (var row in rows.Where(row => row.Sequence >= firstSequence))
        {
            switch (row.Role)
            {
                case AssistantMessageRole.User:
                    messages.Add(new ChatMessage(ChatRole.User, row.Content));
                    break;

                case AssistantMessageRole.Assistant:
                    messages.Add(new ChatMessage(ChatRole.Assistant, row.Content));
                    break;

                case AssistantMessageRole.Tool when row is { ToolName: not null, ToolCallId: not null }:
                    var payload = ReadToolPayload(row);

                    // Trip and seat results are needed in the next turn ("ikincisinin koltukları?" → the trip_id is there).
                    // Policy chunks are long and their numbers are specific to the turn; they enter the history as a short note.
                    var result = row.ToolName == SearchPoliciesTool.ToolName ? PolicyResultStub : payload.Result.GetRawText();
                    var arguments = JsonSerializer.Deserialize<Dictionary<string, object?>>(payload.Arguments.GetRawText());

                    messages.Add(new ChatMessage(ChatRole.Assistant, [new FunctionCallContent(row.ToolCallId, row.ToolName, arguments)]));
                    messages.Add(new ChatMessage(ChatRole.Tool, [new FunctionResultContent(row.ToolCallId, result)]));
                    break;

                default:
                    break;
            }
        }

        return messages;
    }

    public static AssistantMessage ToolRow(Guid conversationId, int sequence, ToolCall call, DateTime createdAt) => new()
    {
        ConversationId = conversationId,
        Sequence = sequence,
        Role = AssistantMessageRole.Tool,
        Content = call.Output.Summary,
        ToolName = call.Name,
        ToolCallId = call.CallId,
        ToolPayload = $$"""{"succeeded":{{(call.Output.Succeeded ? "true" : "false")}},"arguments":{{call.ArgumentsJson}},"result":{{call.Output.Json}}}""",
        CreatedAt = createdAt,
    };

    public static string SerializeMetadata(AssistantMessageMetadata metadata) => JsonSerializer.Serialize(metadata, Json);

    public static AssistantMessageMetadata? ReadMetadata(AssistantMessage row) =>
        row.Metadata is null ? null : JsonSerializer.Deserialize<AssistantMessageMetadata>(row.Metadata, Json);

    public static AssistantToolCallDto ToDto(ToolCall call) =>
        new(call.Name, JsonDocument.Parse(call.ArgumentsJson).RootElement.Clone(), call.Output.Succeeded, call.Output.Summary);

    /// <summary>
    /// Converts the rows to the API format: tool rows do not become separate messages, they go into the <c>toolCalls</c>
    /// list of the assistant message that follows them.
    /// </summary>
    public static List<AssistantMessageDto> ToDtos(IReadOnlyList<AssistantMessage> rows)
    {
        var messages = new List<AssistantMessageDto>();
        var pendingToolCalls = new List<AssistantToolCallDto>();

        foreach (var row in rows)
        {
            switch (row.Role)
            {
                case AssistantMessageRole.User:
                    pendingToolCalls.Clear();
                    messages.Add(new AssistantMessageDto(row.Id, row.Sequence, "user", row.Content, row.CreatedAt, [], [], null, [], []));
                    break;

                case AssistantMessageRole.Tool when row.ToolName is not null:
                    var payload = ReadToolPayload(row);
                    pendingToolCalls.Add(new AssistantToolCallDto(row.ToolName, payload.Arguments, payload.Succeeded, row.Content));
                    break;

                case AssistantMessageRole.Assistant:
                    var metadata = ReadMetadata(row);

                    messages.Add(new AssistantMessageDto(
                        row.Id,
                        row.Sequence,
                        "assistant",
                        row.Content,
                        row.CreatedAt,
                        [.. pendingToolCalls],
                        metadata?.Sources ?? [],
                        metadata is null ? null : new AssistantRoutingDto(metadata.Tier, metadata.Model, metadata.RoutingReason),
                        metadata?.Guardrails ?? [],

                        // Rows written in the first phase do not have this field.
                        metadata?.Drafts ?? []));

                    pendingToolCalls.Clear();
                    break;

                default:
                    break;
            }
        }

        return messages;
    }

    private static ToolPayload ReadToolPayload(AssistantMessage row)
    {
        using var document = JsonDocument.Parse(row.ToolPayload ?? "{}");
        var root = document.RootElement;

        return new ToolPayload(
            root.TryGetProperty("succeeded", out var succeeded) && succeeded.ValueKind == JsonValueKind.True,
            root.TryGetProperty("arguments", out var arguments) ? arguments.Clone() : EmptyObject,
            root.TryGetProperty("result", out var result) ? result.Clone() : EmptyObject);
    }

    private static readonly JsonElement EmptyObject = JsonDocument.Parse("{}").RootElement.Clone();

    private readonly record struct ToolPayload(bool Succeeded, JsonElement Arguments, JsonElement Result);
}

/// <summary>Extra data stored in the <c>Metadata</c> column of the assistant message.</summary>
internal sealed record AssistantMessageMetadata(
    string Tier,
    string Model,
    string RoutingReason,
    IReadOnlyList<KnowledgeSource> Sources,
    IReadOnlyList<string> Guardrails,
    IReadOnlyList<AssistantDraftCardDto>? Drafts = null);
