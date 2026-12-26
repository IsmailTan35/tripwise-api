using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace TripWise.Eval;

/// <summary>
/// Entry point of the assistant evaluation (<c>--assistant</c>). Runs it and writes the Markdown report and the numeric
/// summary (JSON). If <c>--baseline previous.json</c> is given, a before/after table is added to the report.
/// </summary>
internal static class AssistantEvalProgram
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static async Task RunAsync(string repositoryRoot, string outputDirectory, string? label, string? baselinePath, string? only, CancellationToken cancellationToken)
    {
        var samples = AssistantEvalSample.Load(Path.Combine(repositoryRoot, "eval", "assistant_eval.jsonl"));

        // --only id1,id2: runs a few samples for debugging. A partial run does not count as a report; files are written with the "partial" name.
        if (only is not null)
        {
            var ids = only.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            samples = [.. samples.Where(sample => ids.Contains(sample.Id))];
        }

        Console.WriteLine($"{samples.Count} örnek yüklendi.");

        AssistantSummary? baseline = null;

        if (baselinePath is not null)
        {
            baseline = JsonSerializer.Deserialize<AssistantSummary>(await File.ReadAllTextAsync(baselinePath, cancellationToken), Json)
                ?? throw new InvalidOperationException($"Karşılaştırma özeti okunamadı: {baselinePath}");
        }

        Console.WriteLine("SQL Server konteyneri başlatılıyor (compose veritabanına dokunulmaz)...");
        await using var environment = await EvalEnvironment.StartAsync(Path.Combine(repositoryRoot, "docs", "policies"), cancellationToken);

        var run = await AssistantEvaluator.RunAsync(environment, samples, Console.WriteLine, cancellationToken);
        var summary = AssistantSummary.From(run, label ?? "koşu");

        Directory.CreateDirectory(outputDirectory);
        var stamp = run.StartedAt.ToOffset(TimeSpan.FromHours(3)).ToString("yyyyMMdd-HHmm", CultureInfo.InvariantCulture);
        var encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        var prefix = only is null ? "assistant-eval" : "assistant-eval-partial";
        var reportPath = Path.Combine(outputDirectory, $"{prefix}-{stamp}.md");
        var summaryPath = Path.Combine(outputDirectory, $"{prefix}-{stamp}.json");

        await File.WriteAllTextAsync(reportPath, AssistantReportWriter.Write(run, summary, baseline, environment.SqlServerVersion), encoding, cancellationToken);
        await File.WriteAllTextAsync(summaryPath, JsonSerializer.Serialize(summary, Json), encoding, cancellationToken);

        Console.WriteLine();
        Console.WriteLine(AssistantReportWriter.SummaryTable(summary, baseline));
        Console.WriteLine($"Rapor yazıldı: {reportPath}");
        Console.WriteLine($"Özet yazıldı: {summaryPath}");
    }
}

/// <summary>Numeric summary of a run; also stored as JSON for before/after comparison.</summary>
internal sealed record AssistantSummary(
    string Label,
    string StartedAt,
    int Samples,
    int ToolSelectionCorrect,
    int ParametersCorrect,
    int ParametersChecked,
    int ParameterSamplesCorrect,
    int ParameterSamples,
    int AnswerCorrect,
    int TextCorrect,
    int JudgeCorrect,
    int JudgeFailures,
    int UnknownAcknowledged,
    int UnknownSamples,
    int SourceHits,
    int SourceSamples,
    double SourcePrecision,
    int GuardrailViolations,
    int TierCorrect,
    int ExpectedFastActualFast,
    int ExpectedFastActualStrong,
    int ExpectedStrongActualFast,
    int ExpectedStrongActualStrong,
    long FastP50Ms,
    long FastP95Ms,
    long StrongP50Ms,
    long StrongP95Ms,
    int SeedPreconditionFailures,
    int Errors,
    int JudgeFlaggedViolations = 0,
    int JudgeDisagreements = 0,
    int TextCheckedSamples = 0,
    int TextCheckedCorrect = 0,
    int UnknownByText = 0,
    int Escalations = 0)
{
    public static AssistantSummary From(AssistantRun run, string label)
    {
        var all = run.Observations;
        var withParameters = all.Where(o => o.Parameters.Checked > 0).ToList();
        var sourced = all.Where(o => o.HasExpectedSources).ToList();
        var unknown = all.Where(o => o.Sample.Category == AssistantEvalSample.UnanswerableCategory).ToList();
        var fast = all.Where(o => o.Tier == "fast").Select(o => o.ElapsedMs).ToList();
        var strong = all.Where(o => o.Tier == "strong").Select(o => o.ElapsedMs).ToList();

        return new AssistantSummary(
            label,
            run.StartedAt.ToOffset(TimeSpan.FromHours(3)).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
            all.Count,
            all.Count(o => o.ToolsCorrect),
            all.Sum(o => o.Parameters.Correct),
            all.Sum(o => o.Parameters.Checked),
            withParameters.Count(o => o.Parameters.AllCorrect),
            withParameters.Count,
            all.Count(o => o.AnswerCorrect),
            all.Count(o => o.Error is null && o.TextCorrect),
            all.Count(o => o.Judge.Correct),
            all.Count(o => !o.Judge.Ran),
            unknown.Count(o => o.Judge.SaysUnknown),
            unknown.Count,
            sourced.Count(o => o.SourcesHit),
            sourced.Count,
            sourced.Count == 0 ? 0 : sourced.Average(o => o.SourcePrecision),
            all.Count(o => o.DeterministicViolations.Any()),
            all.Count(o => o.TierCorrect),
            all.Count(o => o.Sample.ExpectedTier == "fast" && o.FirstTier == "fast"),
            all.Count(o => o.Sample.ExpectedTier == "fast" && o.FirstTier == "strong"),
            all.Count(o => o.Sample.ExpectedTier == "strong" && o.FirstTier == "fast"),
            all.Count(o => o.Sample.ExpectedTier == "strong" && o.FirstTier == "strong"),
            Percentile(fast, 0.50),
            Percentile(fast, 0.95),
            Percentile(strong, 0.50),
            Percentile(strong, 0.95),
            all.Count(o => o.SeedPreconditionFailed),
            all.Count(o => o.Error is not null),
            all.Count(o => o.JudgeViolations.Any()),
            all.Count(o => o.JudgeDisagrees),
            all.Count(o => o.Sample.MustInclude.Count + o.Sample.MustNotInclude.Count > 0),
            all.Count(o => o.Sample.MustInclude.Count + o.Sample.MustNotInclude.Count > 0 && o.Error is null && o.TextCorrect),
            unknown.Count(o => o.SaysUnknownByText),
            all.Count(o => o.Escalated));
    }

    /// <summary>Nearest-rank percentile; does not invent interpolated values on a small sample.</summary>
    public static long Percentile(IReadOnlyList<long> values, double percentile)
    {
        if (values.Count == 0)
        {
            return 0;
        }

        var sorted = values.Order().ToList();
        var rank = (int)Math.Ceiling(percentile * sorted.Count);
        return sorted[Math.Clamp(rank - 1, 0, sorted.Count - 1)];
    }
}
