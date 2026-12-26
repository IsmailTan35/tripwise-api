using System.Text.Json;

namespace TripWise.Eval;

/// <summary>One line of the evaluation set (only the fields used by the RAG measurement).</summary>
internal sealed record EvalSample(
    string Id,
    string Set,
    string Category,
    string Question,
    string? Company,
    IReadOnlyList<string> Tags,
    IReadOnlyList<string> MustInclude,
    IReadOnlyList<string> MustNotInclude,
    IReadOnlyList<ExpectedSource> ExpectedSources)
{
    public const string PolicyCategory = "policy";
    public const string UnanswerableCategory = "unanswerable";

    public bool IsAnswerable => Category == PolicyCategory;

    /// <summary>
    /// Reads the JSONL file and returns only the <c>policy</c> and <c>unanswerable</c> categories. The company filter is
    /// taken from the <c>company</c> parameter of the expected <c>search_policies</c> call in the set.
    /// </summary>
    public static List<EvalSample> Load(string path)
    {
        var set = Path.GetFileNameWithoutExtension(path);
        var samples = new List<EvalSample>();

        foreach (var line in File.ReadLines(path).Where(line => !string.IsNullOrWhiteSpace(line)))
        {
            using var document = JsonDocument.Parse(line);
            var root = document.RootElement;
            var category = root.GetProperty("category").GetString()!;

            if (category is not (PolicyCategory or UnanswerableCategory))
            {
                continue;
            }

            string? company = null;

            if (root.TryGetProperty("expected_tools", out var tools))
            {
                foreach (var tool in tools.EnumerateArray())
                {
                    if (tool.GetProperty("name").GetString() == "search_policies"
                        && tool.TryGetProperty("args", out var args)
                        && args.TryGetProperty("company", out var companyValue))
                    {
                        company = companyValue.GetString();
                    }
                }
            }

            var answer = root.GetProperty("expected_answer");

            samples.Add(new EvalSample(
                root.GetProperty("id").GetString()!,
                set,
                category,
                root.GetProperty("question").GetString()!,
                company,
                Strings(root, "tags"),
                Strings(answer, "must_include"),
                Strings(answer, "must_not_include"),
                [.. root.GetProperty("expected_sources").EnumerateArray().Select(source =>
                    new ExpectedSource(source.GetProperty("file").GetString()!, source.GetProperty("section").GetString()!))]));
        }

        return samples;
    }

    private static List<string> Strings(JsonElement parent, string property) =>
        parent.TryGetProperty(property, out var array) ? [.. array.EnumerateArray().Select(item => item.GetString()!)] : [];
}

internal readonly record struct ExpectedSource(string File, string Section);
