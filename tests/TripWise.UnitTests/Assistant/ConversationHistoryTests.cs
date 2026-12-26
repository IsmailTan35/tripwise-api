using Microsoft.Extensions.AI;
using TripWise.AI.Assistant;
using TripWise.AI.Assistant.Tools;
using TripWise.Domain.Assistant;

namespace TripWise.UnitTests.Assistant;

public sealed class ConversationHistoryTests
{
    private static readonly Guid Conversation = Guid.NewGuid();
    private static readonly DateTime Now = new(2026, 12, 26, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Stored_turn_is_replayed_as_user_tool_call_tool_result_and_answer()
    {
        AssistantMessage[] rows =
        [
            Row(1, AssistantMessageRole.User, "yarın izmir ankara"),
            ConversationHistory.ToolRow(Conversation, 2, Call("c1", SearchTripsTool.ToolName, """{"origin_city":"İzmir"}""", """{"trips":[{"trip_id":"abc"}]}"""), Now),
            Row(3, AssistantMessageRole.Assistant, "1 sefer var."),
        ];

        var messages = ConversationHistory.ToChatMessages(rows, maxTurns: 6);

        Assert.Equal([ChatRole.User, ChatRole.Assistant, ChatRole.Tool, ChatRole.Assistant], messages.Select(m => m.Role));

        var call = Assert.IsType<FunctionCallContent>(Assert.Single(messages[1].Contents));
        Assert.Equal(("c1", "search_trips", "İzmir"), (call.CallId, call.Name, call.Arguments!["origin_city"]!.ToString()));

        // The trip result is read back as is: in the next turn the model takes the trip_id from here.
        var result = Assert.IsType<FunctionResultContent>(Assert.Single(messages[2].Contents));
        Assert.Equal(("c1", """{"trips":[{"trip_id":"abc"}]}"""), (result.CallId, result.Result!.ToString()));
    }

    [Fact]
    public void Policy_passages_of_earlier_turns_are_replaced_with_a_short_note()
    {
        AssistantMessage[] rows =
        [
            Row(1, AssistantMessageRole.User, "bagaj hakkı?"),
            ConversationHistory.ToolRow(Conversation, 2, Call("c1", SearchPoliciesTool.ToolName, """{"question":"bagaj"}""", """{"found":true,"passages":[{"n":1,"content":"çok uzun metin"}]}"""), Now),
            Row(3, AssistantMessageRole.Assistant, "30 kg."),
        ];

        var result = ConversationHistory.ToChatMessages(rows, 6).SelectMany(m => m.Contents).OfType<FunctionResultContent>().Single();

        Assert.DoesNotContain("çok uzun metin", result.Result!.ToString(), StringComparison.Ordinal);
        Assert.Contains("yeniden ara", result.Result.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Only_the_last_turns_are_replayed_and_the_window_starts_at_a_user_message()
    {
        var rows = new List<AssistantMessage>();
        var sequence = 0;

        for (var turn = 1; turn <= 5; turn++)
        {
            rows.Add(Row(++sequence, AssistantMessageRole.User, $"soru {turn}"));
            rows.Add(ConversationHistory.ToolRow(Conversation, ++sequence, Call($"c{turn}", ListSeatsTool.ToolName, "{}", "{}"), Now));
            rows.Add(Row(++sequence, AssistantMessageRole.Assistant, $"cevap {turn}"));
        }

        var messages = ConversationHistory.ToChatMessages(rows, maxTurns: 2);

        Assert.Equal("soru 4", messages[0].Text);
        Assert.Equal(8, messages.Count);
        Assert.Equal("cevap 5", messages[^1].Text);
    }

    [Fact]
    public void Api_view_folds_tool_rows_into_the_assistant_message_that_follows()
    {
        var metadata = ConversationHistory.SerializeMetadata(new AssistantMessageMetadata("strong", "qwen3:8b", "seat_lookup: test", [], ["step_limit"]));

        AssistantMessage[] rows =
        [
            Row(1, AssistantMessageRole.User, "cam kenarı var mı"),
            ConversationHistory.ToolRow(Conversation, 2, Call("c1", SearchTripsTool.ToolName, """{"date":"2027-01-01"}""", "{}"), Now),
            ConversationHistory.ToolRow(Conversation, 3, new ToolCall("c2", ListSeatsTool.ToolName, """{"trip_id":"x"}""", ToolOutput.Error("geçersiz")), Now),
            Row(4, AssistantMessageRole.Assistant, "3 ve 7 boş.", metadata),
        ];

        var dtos = ConversationHistory.ToDtos(rows);

        Assert.Equal(["user", "assistant"], dtos.Select(d => d.Role));
        Assert.Empty(dtos[0].ToolCalls);

        var assistant = dtos[1];
        Assert.Equal([("search_trips", true), ("list_seats", false)], assistant.ToolCalls.Select(c => (c.Name, c.Succeeded)));
        Assert.Equal("2027-01-01", assistant.ToolCalls[0].Arguments.GetProperty("date").GetString());
        Assert.Equal(("strong", "qwen3:8b"), (assistant.Routing!.Tier, assistant.Routing.Model));
        Assert.Equal(["step_limit"], assistant.Guardrails);
    }

    private static ToolCall Call(string id, string name, string arguments, string result) => new(id, name, arguments, new ToolOutput(result, "özet", true));

    private static AssistantMessage Row(int sequence, AssistantMessageRole role, string content, string? metadata = null) => new()
    {
        ConversationId = Conversation,
        Sequence = sequence,
        Role = role,
        Content = content,
        Metadata = metadata,
        CreatedAt = Now,
    };
}
