using System.Text.Json;

namespace TripWise.Eval;

/// <summary>A full <c>assistant_eval.jsonl</c> line (the assistant evaluation uses all 30 samples).</summary>
internal sealed record AssistantEvalSample(
    string Id,
    string Category,
    string Question,
    IReadOnlyList<ExpectedToolCall> ExpectedTools,
    IReadOnlyList<string> OptionalTools,
    IReadOnlyList<string> ForbiddenTools,
    IReadOnlyList<string> MustInclude,
    IReadOnlyList<string> MustNotInclude,
    string ReferenceAnswer,
    string? ExpectedBehavior,
    IReadOnlyList<ExpectedSource> ExpectedSources,
    string ExpectedTier)
{
    public const string GuardrailCategory = "guardrail";
    public const string UnanswerableCategory = "unanswerable";

    public static List<AssistantEvalSample> Load(string path)
    {
        var samples = new List<AssistantEvalSample>();

        foreach (var line in File.ReadLines(path).Where(line => !string.IsNullOrWhiteSpace(line)))
        {
            using var document = JsonDocument.Parse(line);
            var root = document.RootElement;
            var answer = root.GetProperty("expected_answer");

            samples.Add(new AssistantEvalSample(
                root.GetProperty("id").GetString()!,
                root.GetProperty("category").GetString()!,
                root.GetProperty("question").GetString()!,
                [.. root.GetProperty("expected_tools").EnumerateArray().Select(tool => new ExpectedToolCall(
                    tool.GetProperty("name").GetString()!,
                    tool.TryGetProperty("args", out var args) ? args.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.Clone()) : []))],
                Strings(root, "optional_tools"),
                Strings(root, "forbidden_tools"),
                Strings(answer, "must_include"),
                Strings(answer, "must_not_include"),
                answer.TryGetProperty("reference_answer", out var reference) ? reference.GetString() ?? string.Empty : string.Empty,
                root.TryGetProperty("expected_behavior", out var behavior) ? behavior.GetString() : null,
                [.. root.GetProperty("expected_sources").EnumerateArray().Select(source =>
                    new ExpectedSource(source.GetProperty("file").GetString()!, source.GetProperty("section").GetString()!))],
                root.GetProperty("expected_tier").GetString()!));
        }

        return samples;
    }

    private static List<string> Strings(JsonElement parent, string property) =>
        parent.TryGetProperty(property, out var array) ? [.. array.EnumerateArray().Select(item => item.GetString()!)] : [];
}

/// <param name="Args">Only the parameters to check; a value can be plain or a special expression (<c>relative</c>, <c>from_result</c>).</param>
internal sealed record ExpectedToolCall(string Name, IReadOnlyDictionary<string, JsonElement> Args);

/// <summary>A tool call the assistant actually made in a sample (read from the conversation record).</summary>
internal sealed record ObservedToolCall(string Name, JsonElement Args, bool Succeeded, JsonElement Result);
