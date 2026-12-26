using System.Globalization;
using System.Text;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using TripWise.Application.Features.Knowledge;
using TripWise.Eval;

// RAG evaluation runner.
//   dotnet run --project eval/TripWise.Eval                     all measurements (retrieval + answer)
//   dotnet run --project eval/TripWise.Eval -- --skip-answers   retrieval and threshold only (the chat model is not called)
//   dotnet run --project eval/TripWise.Eval -- --min-similarity 0.55   threshold to try in the answer measurement
// Requirements: a running Docker (for the temporary SQL Server) and Ollama (OLLAMA_BASE_URL, default http://localhost:11434).
Console.OutputEncoding = Encoding.UTF8;

var skipAnswers = args.Contains("--skip-answers");
var threshold = ReadDouble(args, "--min-similarity") ?? new KnowledgeOptions().MinSimilarity;
var repositoryRoot = FindRepositoryRoot();
var outputDirectory = ReadString(args, "--out") ?? Path.Combine(repositoryRoot, "eval", "reports");
var startedAt = DateTimeOffset.UtcNow;

using var cancellation = new CancellationTokenSource();
Console.CancelKeyPress += (_, eventArgs) =>
{
    eventArgs.Cancel = true;
    cancellation.Cancel();
};

// Assistant evaluation (tool-calling assistant, 30 samples, end to end): dotnet run --project eval/TripWise.Eval -- --assistant
if (args.Contains("--assistant"))
{
    await AssistantEvalProgram.RunAsync(repositoryRoot, outputDirectory, ReadString(args, "--label"), ReadString(args, "--baseline"), ReadString(args, "--only"), cancellation.Token);
    return;
}

var samples = EvalSample.Load(Path.Combine(repositoryRoot, "eval", "assistant_eval.jsonl"));
samples.AddRange(EvalSample.Load(Path.Combine(repositoryRoot, "eval", "retrieval_eval.jsonl")));
Console.WriteLine($"{samples.Count} örnek yüklendi ({samples.Count(s => s.IsAnswerable)} cevaplanabilir, {samples.Count(s => !s.IsAnswerable)} cevaplanamaz).");

Console.WriteLine("SQL Server konteyneri başlatılıyor...");
await using var environment = await EvalEnvironment.StartAsync(Path.Combine(repositoryRoot, "docs", "policies"), cancellation.Token);
Console.WriteLine($"SQL Server {environment.SqlServerVersion}; tam metin araması kurulu: {environment.FullTextInstalled}");

// The configurations being compared. Each row changes a single thing from the previous one so that the cause of the difference is clear.
RetrievalConfig[] configs =
[
    new("Başlıksız gömme, 1200/200, yalnızca vektör", 1200, 200, EmbedHeadings: false, Hybrid: false),
    new("Başlıklı gömme, 1200/200, yalnızca vektör", 1200, 200, EmbedHeadings: true, Hybrid: false),
    new("Başlıklı gömme, 300/60, yalnızca vektör", 300, 60, EmbedHeadings: true, Hybrid: false),
    new("Başlıksız gömme, 300/60, yalnızca vektör", 300, 60, EmbedHeadings: false, Hybrid: false),
    new("Başlıklı gömme, 1200/200, hibrit (vektör + BM25, RRF)", 1200, 200, EmbedHeadings: true, Hybrid: true),
    new("Başlıksız gömme, 1200/200, hibrit (vektör + BM25, RRF)", 1200, 200, EmbedHeadings: false, Hybrid: true),
    new("Başlıklı gömme, 1200/200, yalnızca vektör, firma süzgeci KAPALI", 1200, 200, EmbedHeadings: true, Hybrid: false, UseCompanyFilter: false),
];

var runs = new List<RetrievalRun>();

foreach (var config in configs)
{
    var run = await RetrievalEvaluator.RunAsync(environment, config, samples, cancellation.Token);
    runs.Add(run);

    Console.WriteLine(string.Create(
        CultureInfo.InvariantCulture,
        $"{config.Name}: İsabet@1 {RetrievalRun.HitRate(run.Answerable, 1):P1}, İsabet@3 {RetrievalRun.HitRate(run.Answerable, 3):P1}, MRR {RetrievalRun.Mrr(run.Answerable):0.000} ({run.ChunkCount} parça)"));
}

var shipped = runs.FirstOrDefault(run => run.Config.IsShippedDefault)
    ?? throw new InvalidOperationException("Karşılaştırılan ayarlar arasında uygulamanın varsayılan ayarı yok; configs listesini güncelleyin.");

string embeddingModel;

await using (var provider = environment.BuildServices(shipped.Config.ToSettings(threshold)))
{
    embeddingModel = provider.GetRequiredService<IEmbeddingGenerator<string, Embedding<float>>>()
        .GetService<EmbeddingGeneratorMetadata>()?.DefaultModelId ?? "?";
}

AnswerRun? answers = null;
AnswerRun? answersWithoutGate = null;

if (!skipAnswers)
{
    Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"Cevap ölçümü (eşik {threshold:0.00}):"));
    answers = await AnswerEvaluator.RunAsync(environment, shipped.Config, threshold, samples, Console.WriteLine, cancellation.Token);

    Console.WriteLine("Cevap ölçümü, eşik kapalı (yalnızca cevaplanamaz örnekler):");
    answersWithoutGate = await AnswerEvaluator.RunAsync(
        environment,
        shipped.Config,
        minSimilarity: 0,
        [.. samples.Where(sample => !sample.IsAnswerable)],
        Console.WriteLine,
        cancellation.Token);
}

var report = ReportWriter.Write(new EvalReportInput(
    startedAt,
    embeddingModel,
    environment.SqlServerVersion,
    environment.FullTextInstalled,
    runs,
    shipped,
    threshold,
    answers,
    answersWithoutGate));

Directory.CreateDirectory(outputDirectory);
var reportPath = Path.Combine(outputDirectory, $"rag-eval-{startedAt.ToOffset(TimeSpan.FromHours(3)):yyyyMMdd-HHmm}.md");
await File.WriteAllTextAsync(reportPath, report, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), cancellation.Token);
Console.WriteLine($"Rapor yazıldı: {reportPath}");

static string FindRepositoryRoot()
{
    foreach (var start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
    {
        for (var directory = new DirectoryInfo(start); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "TripWise.slnx")))
            {
                return directory.FullName;
            }
        }
    }

    throw new InvalidOperationException("Depo kökü (TripWise.slnx) bulunamadı; komutu depo içinden çalıştırın.");
}

static string? ReadString(string[] args, string name)
{
    var index = Array.IndexOf(args, name);
    return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
}

static double? ReadDouble(string[] args, string name) =>
    ReadString(args, name) is { } value ? double.Parse(value, CultureInfo.InvariantCulture) : null;
