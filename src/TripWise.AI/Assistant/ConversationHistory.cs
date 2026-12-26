using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.AI;
using TripWise.AI.Assistant.Tools;
using TripWise.Application.Features.Assistant;
using TripWise.Application.Features.Knowledge;
using TripWise.Domain.Assistant;

namespace TripWise.AI.Assistant;

/// <summary>
/// Veritabanındaki konuşma satırları (<see cref="AssistantMessage"/>) ile modelin mesaj biçimi
/// (<see cref="ChatMessage"/>) ve API'nin döndürdüğü biçim arasındaki çeviri.
/// </summary>
/// <remarks>
/// Saklama düzeni: kullanıcı mesajı bir satır; her araç çağrısı bir satır (parametreler + sonuç,
/// <c>ToolPayload</c>); asistanın cevabı bir satır (<c>Metadata</c>: katman, model, kaynaklar, korumalar).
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
    /// Son <paramref name="maxTurns"/> kullanıcı turunu modele geri okunacak mesajlara çevirir. Pencere her zaman bir
    /// kullanıcı mesajıyla başlar; araç çağrısı ile sonucu birbirinden ayrılmaz (ayrılırsa model sunucusu isteği reddeder).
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

                    // Sefer ve koltuk sonuçları sonraki turda gerekir ("ikincisinin koltukları?" → trip_id oradadır).
                    // Politika parçaları uzundur ve numaraları tura özeldir; geçmişe kısa bir not olarak girer.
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
    /// Satırları API biçimine çevirir: araç satırları ayrı mesaj olmaz, kendilerinden sonra gelen asistan mesajının
    /// <c>toolCalls</c> listesine girer.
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

                        // İlk aşamada yazılmış satırlarda bu alan yoktur.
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

/// <summary>Asistan mesajının <c>Metadata</c> sütununda saklanan ek veri.</summary>
internal sealed record AssistantMessageMetadata(
    string Tier,
    string Model,
    string RoutingReason,
    IReadOnlyList<KnowledgeSource> Sources,
    IReadOnlyList<string> Guardrails,
    IReadOnlyList<AssistantDraftCardDto>? Drafts = null);
