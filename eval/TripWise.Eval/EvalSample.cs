using System.Text.Json;

namespace TripWise.Eval;

/// <summary>Değerlendirme setinin bir satırı (yalnızca RAG ölçümünün kullandığı alanlar).</summary>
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
    /// JSONL dosyasını okur ve yalnızca <c>policy</c> ile <c>unanswerable</c> kategorilerini döner. Firma süzgeci,
    /// setteki beklenen <c>search_policies</c> çağrısının <c>company</c> parametresinden alınır.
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
