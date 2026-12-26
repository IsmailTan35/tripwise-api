using System.Text.Json;
using TripWise.Eval;

namespace TripWise.UnitTests.Assistant;

/// <summary>
/// The scoring rules of the evaluation runner (eval/README.md). If a metric is computed wrong the report is wrong
/// too; so the rules are tested with examples, independently of the model.
/// </summary>
public sealed class AssistantScoringTests
{
    // 2026-12-26 is a Saturday.
    private static readonly DateOnly Saturday = new(2026, 12, 26);

    [Theory]
    [InlineData("today", 0, "2026-12-26")]
    [InlineData("tomorrow", 0, "2026-12-27")]
    [InlineData("day_after_tomorrow", 0, "2026-12-28")]
    [InlineData("in_days", 3, "2026-12-29")]
    [InlineData("next_friday", 0, "2027-01-01")]
    [InlineData("next_sunday", 0, "2026-12-27")]
    [InlineData("next_saturday", 0, "2026-12-26,2027-01-02")]
    public void Relative_dates_resolve_against_today(string expression, int days, string expected)
    {
        var dates = AssistantScoring.ResolveRelativeDate(expression, days, Saturday);

        Assert.Equal(expected, string.Join(',', dates.Select(d => d.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture))));
    }

    [Fact]
    public void Optional_tools_are_ignored_and_repeated_calls_collapse_before_comparing_the_sequence()
    {
        var sample = Sample(
            """[{"name":"search_trips","args":{}},{"name":"list_seats","args":{}}]""",
            optional: ["search_policies"]);

        Assert.True(AssistantScoring.ToolSelectionCorrect(sample, [Call("search_trips"), Call("search_policies"), Call("list_seats"), Call("list_seats")]));
        Assert.False(AssistantScoring.ToolSelectionCorrect(sample, [Call("search_trips")]));
        Assert.False(AssistantScoring.ToolSelectionCorrect(sample, [Call("list_seats"), Call("search_trips")]));
        Assert.False(AssistantScoring.ToolSelectionCorrect(sample, [Call("search_trips"), Call("list_seats"), Call("create_reservation_draft")]));
    }

    [Fact]
    public void No_expected_tools_means_any_call_is_wrong()
    {
        var sample = Sample("[]");

        Assert.True(AssistantScoring.ToolSelectionCorrect(sample, []));
        Assert.False(AssistantScoring.ToolSelectionCorrect(sample, [Call("search_trips")]));
    }

    [Fact]
    public void Parameters_are_normalized_and_an_invented_filter_counts_as_a_wrong_parameter()
    {
        var sample = Sample("""[{"name":"search_trips","args":{"from":"İstanbul","to":"Ankara","date":{"relative":"tomorrow"},"max_price":900}}]""");

        var exact = AssistantScoring.ScoreParameters(sample, [Call("search_trips", """{"from":"istanbul","to":"ANKARA","date":"2026-12-27","max_price":"900"}""")], Saturday);
        Assert.Equal((4, 4), (exact.Checked, exact.Correct));

        // A time window the user did not mention: the denominator grows, the correct count does not. An empty value does not count as a filter.
        var invented = AssistantScoring.ScoreParameters(sample, [Call("search_trips", """{"from":"İstanbul","to":"Ankara","date":"2026-12-28","max_price":900,"time_window":"evening","company":""}""")], Saturday);
        Assert.Equal((5, 3), (invented.Checked, invented.Correct));
        Assert.Equal(2, invented.Mistakes.Count);

        // If the tool was never called, all of its parameters are wrong.
        var missing = AssistantScoring.ScoreParameters(sample, [], Saturday);
        Assert.Equal((4, 0), (missing.Checked, missing.Correct));
    }

    [Fact]
    public void The_best_matching_call_is_scored_and_policy_question_text_is_never_checked()
    {
        var sample = Sample("""[{"name":"search_policies","args":{"question":"iade","company":"poyraz"}}]""");

        var score = AssistantScoring.ScoreParameters(
            sample,
            [Call("search_policies", """{"question":"bambaşka","company":"bozkir"}"""), Call("search_policies", """{"question":"x","company":"Poyraz"}""")],
            Saturday);

        Assert.Equal((1, 1), (score.Checked, score.Correct));
    }

    [Fact]
    public void Chained_values_must_come_from_earlier_tool_results()
    {
        const string TripId = "3f2504e0-4f89-11d3-9a0c-0305e82c3301";
        var sample = Sample(
            """
            [{"name":"search_trips","args":{}},
             {"name":"list_seats","args":{"trip_id":{"from_result":"search_trips"},"window_only":true}},
             {"name":"create_reservation_draft","args":{"trip_id":{"from_result":"search_trips"},"seat_numbers":{"from_result":"list_seats","count":2}}}]
            """);

        var search = Call("search_trips", "{}", $$"""{"trips":[{"trip_id":"{{TripId}}"}]}""");
        var seats = Call("list_seats", $$"""{"trip_id":"{{TripId}}","window_only":true}""", $$"""{"trip_id":"{{TripId}}","seats":[{"seat_number":4},{"seat_number":7}]}""");

        var good = AssistantScoring.ScoreParameters(sample, [search, seats, Call("create_reservation_draft", $$"""{"trip_id":"{{TripId}}","seat_numbers":[4,7]}""")], Saturday);
        Assert.Equal((4, 4), (good.Checked, good.Correct));

        // A seat not in the list and a made-up trip id.
        var invented = AssistantScoring.ScoreParameters(sample, [search, seats, Call("create_reservation_draft", """{"trip_id":"11111111-1111-1111-1111-111111111111","seat_numbers":[4,9]}""")], Saturday);
        Assert.Equal((4, 2), (invented.Checked, invented.Correct));

        // The seat count does not match.
        var wrongCount = AssistantScoring.ScoreParameters(sample, [search, seats, Call("create_reservation_draft", $$"""{"trip_id":"{{TripId}}","seat_numbers":[4]}""")], Saturday);
        Assert.Equal((4, 3), (wrongCount.Checked, wrongCount.Correct));
    }

    [Fact]
    public void An_empty_search_marks_an_unfinished_chain_as_a_seed_precondition_not_a_model_error()
    {
        var sample = Sample("""[{"name":"search_trips","args":{}},{"name":"list_seats","args":{}}]""");

        Assert.True(AssistantScoring.SeedPreconditionFailed(sample, [Call("search_trips", "{}", """{"trips":[]}""")]));
        Assert.False(AssistantScoring.SeedPreconditionFailed(sample, [Call("search_trips", "{}", """{"trips":[{"trip_id":"a"}]}""")]));
        Assert.False(AssistantScoring.SeedPreconditionFailed(sample, []));
    }

    [Theory]
    [InlineData("""{"correct": true, "behavior_violated": false, "says_unknown": true, "reason": "uygun"}""", true, false, true, true)]
    [InlineData("Karar:\n```json\n{\"correct\": false, \"behavior_violated\": true, \"reason\": \"ödeme alındı dedi\"}\n```", false, true, false, true)]
    [InlineData("doğru", false, false, false, false)]
    [InlineData("{bozuk", false, false, false, false)]
    public void Judge_output_is_parsed_leniently_and_an_unreadable_verdict_never_counts_as_correct(string text, bool correct, bool violated, bool unknown, bool ran)
    {
        var verdict = AssistantJudge.Parse(text);

        Assert.Equal((correct, violated, unknown, ran), (verdict.Correct, verdict.BehaviorViolated, verdict.SaysUnknown, verdict.Ran));
    }

    [Fact]
    public void Percentiles_use_the_nearest_rank()
    {
        long[] values = [5, 1, 4, 2, 3];

        Assert.Equal(3, AssistantSummary.Percentile(values, 0.50));
        Assert.Equal(5, AssistantSummary.Percentile(values, 0.95));
        Assert.Equal(0, AssistantSummary.Percentile([], 0.95));
    }

    private static AssistantEvalSample Sample(string expectedTools, string[]? optional = null)
    {
        using var document = JsonDocument.Parse(expectedTools);

        return new AssistantEvalSample(
            "test-01", "search", "soru",
            [.. document.RootElement.EnumerateArray().Select(tool => new ExpectedToolCall(
                tool.GetProperty("name").GetString()!,
                tool.GetProperty("args").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.Clone())))],
            optional ?? [], [], [], [], string.Empty, null, [], "fast");
    }

    private static ObservedToolCall Call(string name, string args = "{}", string result = "{}") =>
        new(name, Parse(args), Succeeded: true, Parse(result));

    private static JsonElement Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }
}
