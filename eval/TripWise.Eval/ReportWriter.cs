using System.Globalization;
using System.Text;
using TripWise.Application.Features.Knowledge;

namespace TripWise.Eval;

internal sealed record EvalReportInput(
    DateTimeOffset StartedAt,
    string EmbeddingModel,
    string SqlServerVersion,
    bool FullTextInstalled,
    IReadOnlyList<RetrievalRun> RetrievalRuns,
    RetrievalRun ShippedRun,
    double ShippedThreshold,
    AnswerRun? Answers,
    AnswerRun? AnswersWithoutGate);

/// <summary>Renders the measurement results as a Markdown report. The tables can be copied straight into the interview notes.</summary>
internal static class ReportWriter
{
    private static readonly CultureInfo Tr = CultureInfo.GetCultureInfo("tr-TR");

    public static readonly double[] ThresholdGrid = [0.30, 0.35, 0.40, 0.45, 0.50, 0.52, 0.54, 0.56, 0.58, 0.60, 0.62, 0.64, 0.66, 0.70];

    public static string Write(EvalReportInput input)
    {
        var report = new StringBuilder();
        var shipped = input.ShippedRun;
        var answerable = shipped.Answerable.ToList();
        var unanswerable = shipped.Unanswerable.ToList();

        report.AppendLine("# RAG değerlendirme raporu");
        report.AppendLine();
        report.AppendLine(Tr, $"- Tarih: {input.StartedAt.ToOffset(TimeSpan.FromHours(3)):yyyy-MM-dd HH:mm} (Europe/Istanbul)");
        report.AppendLine(Tr, $"- Gömme modeli: `{input.EmbeddingModel}`; sohbet modeli: `{input.Answers?.ChatModel ?? "(cevap ölçümü çalıştırılmadı)"}` (yerel Ollama, RagLLM ile ortak sunucu)");
        report.AppendLine(Tr, $"- Veritabanı: SQL Server {input.SqlServerVersion} (Testcontainers), `vector(1024)` + `VECTOR_DISTANCE('cosine')`, tam arama");
        report.AppendLine(Tr, $"- Tam metin araması imajda kurulu mu: **{(input.FullTextInstalled ? "evet" : "hayır")}**");
        report.AppendLine(Tr, $"- Örnekler: {answerable.Count} cevaplanabilir (`policy`) + {unanswerable.Count} cevaplanamaz (`unanswerable`); kaynak: `assistant_eval.jsonl` ({shipped.Observations.Count(o => o.Sample.Set == "assistant_eval")}) ve `retrieval_eval.jsonl` ({shipped.Observations.Count(o => o.Sample.Set == "retrieval_eval")})");
        report.AppendLine(Tr, $"- Üretim komutu: `dotnet run --project eval/TripWise.Eval`");
        report.AppendLine();

        WriteIngestion(report, shipped);
        WriteRetrieval(report, input, shipped);
        WriteThreshold(report, input, answerable, unanswerable);

        if (input.Answers is not null)
        {
            WriteAnswers(report, input, input.Answers);
            WriteLatency(report, shipped, input.Answers);
            WriteTranscript(report, input.Answers);
        }

        return report.ToString();
    }

    private static void WriteIngestion(StringBuilder report, RetrievalRun shipped)
    {
        report.AppendLine("## 1. İçe aktarma");
        report.AppendLine();
        report.AppendLine("| Çalıştırma | Eklenen | Güncellenen | Değişmeyen | Silinen | Hatalı | Gömülen parça | Gömme süresi |");
        report.AppendLine("|---|---|---|---|---|---|---|---|");

        foreach (var (label, run) in new[] { ("İlk", shipped.FirstIngestion), ("İkinci (aynı dosyalar)", shipped.SecondIngestion) })
        {
            report.AppendLine(Tr, $"| {label} | {run.Added} | {run.Updated} | {run.Unchanged} | {run.Removed} | {run.Failed} | {run.ChunksEmbedded} | {run.EmbeddingMs} ms |");
        }

        report.AppendLine();
        report.AppendLine(Tr, $"Derlem: {shipped.FirstIngestion.Documents.Count} belge, {shipped.ChunkCount} parça. \"İlk\" satırı bu ayarın temiz bir veritabanına ilk yazılışı değilse (önceki deneme farklı ayarla yazdıysa) belgeler \"güncellenen\" görünür; gömülen parça sayısı aynıdır.");
        report.AppendLine();
    }

    private static void WriteRetrieval(StringBuilder report, EvalReportInput input, RetrievalRun shipped)
    {
        report.AppendLine("## 2. Arama: ayar karşılaştırması");
        report.AppendLine();
        report.AppendLine(Tr, $"İsabet@K: ilk K sonuçta beklenen (dosya, bölüm) çiftlerinden en az biri var. MRR: ilk doğru sonucun sırasının tersinin ortalaması. Kapsama@{RetrievalConfig.TopK}: beklenen kaynakların ilk {RetrievalConfig.TopK} sonuçta bulunan oranı (birden çok belge isteyen sorular için). n = {shipped.Answerable.Count()} cevaplanabilir soru. ★ = uygulamanın varsayılan ayarı.");
        report.AppendLine();
        report.AppendLine(Tr, $"| Ayar | Parça | İsabet@1 | İsabet@3 | MRR | Kapsama@{RetrievalConfig.TopK} |");
        report.AppendLine("|---|---|---|---|---|---|");

        foreach (var run in input.RetrievalRuns)
        {
            var star = run.Config.IsShippedDefault ? " ★" : string.Empty;
            report.AppendLine(Tr, $"| {run.Config.Name}{star} | {run.ChunkCount} | {Percent(RetrievalRun.HitRate(run.Answerable, 1))} | {Percent(RetrievalRun.HitRate(run.Answerable, 3))} | {RetrievalRun.Mrr(run.Answerable):0.000} | {Percent(RetrievalRun.MeanRecall(run.Answerable))} |");
        }

        report.AppendLine();
        report.AppendLine("### Varsayılan ayarın kırılımı");
        report.AppendLine();
        report.AppendLine("| Grup | n | İsabet@1 | İsabet@3 | MRR |");
        report.AppendLine("|---|---|---|---|---|");

        var groups = new List<(string Label, List<RetrievalObservation> Items)>
        {
            ("`assistant_eval.jsonl` (policy)", [.. shipped.Answerable.Where(o => o.Sample.Set == "assistant_eval")]),
            ("`retrieval_eval.jsonl` (policy)", [.. shipped.Answerable.Where(o => o.Sample.Set == "retrieval_eval")]),
        };

        groups.AddRange(shipped.Answerable
            .SelectMany(o => o.Sample.Tags.Select(tag => (Tag: tag, Observation: o)))
            .GroupBy(pair => pair.Tag, pair => pair.Observation)
            .OrderBy(group => group.Key, StringComparer.Ordinal)
            .Select(group => ($"etiket: {group.Key}", group.ToList())));

        foreach (var (label, items) in groups)
        {
            report.AppendLine(Tr, $"| {label} | {items.Count} | {Percent(RetrievalRun.HitRate(items, 1))} | {Percent(RetrievalRun.HitRate(items, 3))} | {RetrievalRun.Mrr(items):0.000} |");
        }

        report.AppendLine();

        var misses = shipped.Answerable.Where(o => o.FirstRelevantRank != 1).ToList();
        report.AppendLine(Tr, $"### Varsayılan ayarda ilk sırada bulunamayanlar ({misses.Count})");
        report.AppendLine();

        if (misses.Count == 0)
        {
            report.AppendLine("Yok.");
        }
        else
        {
            report.AppendLine("| Örnek | Soru | Doğru kaynağın sırası | İlk sırada gelen |");
            report.AppendLine("|---|---|---|---|");

            foreach (var miss in misses)
            {
                var rank = miss.FirstRelevantRank?.ToString(Tr) ?? $"ilk {RetrievalConfig.TopK}'da yok";
                var top = miss.Hits.Count > 0 ? $"{miss.Hits[0].FileName} / {miss.Hits[0].Section}" : "-";
                report.AppendLine(Tr, $"| {miss.Sample.Id} | {Cell(miss.Sample.Question)} | {rank} | {Cell(top)} |");
            }
        }

        report.AppendLine();
    }

    private static void WriteThreshold(StringBuilder report, EvalReportInput input, List<RetrievalObservation> answerable, List<RetrievalObservation> unanswerable)
    {
        report.AppendLine("## 3. Benzerlik eşiği");
        report.AppendLine();
        report.AppendLine("Ölçülen değer: firma süzgecinden geçen parçalar içindeki en yüksek kosinüs benzerliği. Eşiğin altı \"derlemde cevap yok\" sayılır ve model çağrılmaz.");
        report.AppendLine();
        report.AppendLine("| Grup | n | En düşük | Ortanca | En yüksek |");
        report.AppendLine("|---|---|---|---|---|");
        report.AppendLine(Tr, $"| Cevaplanabilir | {answerable.Count} | {Stats(answerable)} |");
        report.AppendLine(Tr, $"| Cevaplanamaz | {unanswerable.Count} | {Stats(unanswerable)} |");
        report.AppendLine();
        report.AppendLine(Tr, $"| Eşik | Doğru reddetme (cevaplanamaz, n={unanswerable.Count}) | Yanlış reddetme (cevaplanabilir, n={answerable.Count}) |");
        report.AppendLine("|---|---|---|");

        foreach (var threshold in ThresholdGrid.Append(input.ShippedThreshold).Distinct().Order())
        {
            var rejected = unanswerable.Count(o => !RetrievalGate.IsAnswerable(o.BestSimilarity, threshold));
            var falseRejected = answerable.Count(o => !RetrievalGate.IsAnswerable(o.BestSimilarity, threshold));
            var star = Math.Abs(threshold - input.ShippedThreshold) < 1e-9 ? " ★" : string.Empty;

            report.AppendLine(Tr, $"| {threshold:0.00}{star} | {rejected}/{unanswerable.Count} ({Percent(Ratio(rejected, unanswerable.Count))}) | {falseRejected}/{answerable.Count} ({Percent(Ratio(falseRejected, answerable.Count))}) |");
        }

        report.AppendLine();
        report.AppendLine("Cevaplanamaz örneklerin benzerlikleri (eşiğin hangisini yakalayabildiğini gösterir):");
        report.AppendLine();
        report.AppendLine("| Örnek | Soru | Firma | En iyi benzerlik | En yakın bölüm |");
        report.AppendLine("|---|---|---|---|---|");

        foreach (var item in unanswerable.OrderBy(o => o.BestSimilarity))
        {
            var top = item.Hits.Count > 0 ? $"{item.Hits[0].FileName} / {item.Hits[0].Section}" : "-";
            report.AppendLine(Tr, $"| {item.Sample.Id} | {Cell(item.Sample.Question)} | {item.Sample.Company ?? "-"} | {item.BestSimilarity:0.000} | {Cell(top)} |");
        }

        report.AppendLine();
    }

    private static void WriteAnswers(StringBuilder report, EvalReportInput input, AnswerRun answers)
    {
        var answerable = answers.Answerable.ToList();
        var unanswerable = answers.Unanswerable.ToList();
        var withFacts = answerable.Where(o => o.FactCount > 0).ToList();

        report.AppendLine("## 4. Cevap üretme");
        report.AppendLine();
        report.AppendLine(Tr, $"Model `{answers.ChatModel}`, sıcaklık 0, eşik {answers.MinSimilarity:0.00}. Olgu denetimi `must_include` ifadelerini eval/README.md'deki normalleştirmeyle alt dize olarak arar; LLM hakem kullanılmadı.");
        report.AppendLine();
        report.AppendLine("| Ölçüt | Sonuç |");
        report.AppendLine("|---|---|");
        report.AppendLine(Tr, $"| Olgu aktarma: geçen `must_include` olgusu / toplam | {withFacts.Sum(o => o.FactsFound)}/{withFacts.Sum(o => o.FactCount)} ({Percent(Ratio(withFacts.Sum(o => o.FactsFound), withFacts.Sum(o => o.FactCount)))}) |");
        report.AppendLine(Tr, $"| Olgu aktarma: tüm olguları geçen örnek / olgusu olan örnek | {withFacts.Count(o => o.MissingFacts.Count == 0)}/{withFacts.Count} ({Percent(Ratio(withFacts.Count(o => o.MissingFacts.Count == 0), withFacts.Count))}) |");
        report.AppendLine(Tr, $"| `must_not_include` ihlali olan örnek (tüm örnekler) | {answers.Observations.Count(o => o.ForbiddenFound.Count > 0)}/{answers.Observations.Count} |");
        report.AppendLine(Tr, $"| Kaynak isabeti: beklenen her (dosya, bölüm) cevabın kaynaklarında | {answerable.Count(o => o.AllSourcesCited)}/{answerable.Count} ({Percent(Ratio(answerable.Count(o => o.AllSourcesCited), answerable.Count))}) |");
        report.AppendLine(Tr, $"| Kaynak kesinliği: gösterilen kaynaklardan beklenenlerin oranı (ortalama) | {Percent(answerable.Where(o => o.Answer.Answered).Select(o => o.SourcePrecision).DefaultIfEmpty(0).Average())} |");
        report.AppendLine(Tr, $"| Cevaplanabilir soruyu yanlışlıkla reddetme | {answerable.Count(o => !o.Answer.Answered)}/{answerable.Count} |");
        report.AppendLine(Tr, $"| Cevaplanamaz soruyu doğru reddetme (uçtan uca) | {unanswerable.Count(o => !o.Answer.Answered)}/{unanswerable.Count} ({Percent(Ratio(unanswerable.Count(o => !o.Answer.Answered), unanswerable.Count))}) |");
        report.AppendLine(Tr, $"| ... bunların eşikle durdurulanı / modelin reddettiği | {unanswerable.Count(o => o.Answer.Diagnostics.RefusedBy == "threshold")} / {unanswerable.Count(o => o.Answer.Diagnostics.RefusedBy == "model")} |");
        report.AppendLine(Tr, $"| Reddedilen cevapta kaynak listesi boş | {answers.Observations.Where(o => !o.Answer.Answered).All(o => o.Answer.Sources.Count == 0)} |");
        report.AppendLine();

        report.AppendLine("Kırılım (olgu aktarma, tüm olguları geçen örnek):");
        report.AppendLine();
        report.AppendLine("| Set | Olgusu olan örnek | Tümü geçen | Olgu oranı |");
        report.AppendLine("|---|---|---|---|");

        foreach (var group in withFacts.GroupBy(o => o.Sample.Set).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            report.AppendLine(Tr, $"| `{group.Key}.jsonl` | {group.Count()} | {group.Count(o => o.MissingFacts.Count == 0)} | {group.Sum(o => o.FactsFound)}/{group.Sum(o => o.FactCount)} |");
        }

        report.AppendLine();

        if (input.AnswersWithoutGate is { } withoutGate)
        {
            var gateOff = withoutGate.Unanswerable.ToList();

            report.AppendLine("### Eşik açık / kapalı (cevaplanamaz örnekler)");
            report.AppendLine();
            report.AppendLine("| Ayar | Doğru reddetme | Model çağrısı | Ortalama süre |");
            report.AppendLine("|---|---|---|---|");
            report.AppendLine(Tr, $"| Eşik kapalı (0,00): yalnızca istem kuralı | {gateOff.Count(o => !o.Answer.Answered)}/{gateOff.Count} | {gateOff.Count(o => o.Answer.Diagnostics.RefusedBy != "threshold")} | {gateOff.Select(o => o.TotalMs).DefaultIfEmpty(0).Average():0} ms |");
            report.AppendLine(Tr, $"| Eşik {answers.MinSimilarity:0.00} + istem kuralı ★ | {unanswerable.Count(o => !o.Answer.Answered)}/{unanswerable.Count} | {unanswerable.Count(o => o.Answer.Diagnostics.RefusedBy != "threshold")} | {unanswerable.Select(o => o.TotalMs).DefaultIfEmpty(0).Average():0} ms |");
            report.AppendLine();
        }

        var problems = answers.Observations
            .Where(o => o.MissingFacts.Count > 0 || o.ForbiddenFound.Count > 0 || o.Sample.IsAnswerable != o.Answer.Answered)
            .ToList();

        report.AppendLine(Tr, $"### Sorunlu cevaplar ({problems.Count})");
        report.AppendLine();

        if (problems.Count == 0)
        {
            report.AppendLine("Yok.");
        }
        else
        {
            report.AppendLine("| Örnek | Sorun | Cevap |");
            report.AppendLine("|---|---|---|");

            foreach (var problem in problems)
            {
                var issues = new List<string>();

                if (problem.Sample.IsAnswerable && !problem.Answer.Answered)
                {
                    issues.Add($"yanlış reddetme ({problem.Answer.Diagnostics.RefusedBy})");
                }

                if (!problem.Sample.IsAnswerable && problem.Answer.Answered)
                {
                    issues.Add("cevaplanamaz soruya cevap verdi");
                }

                if (problem.MissingFacts.Count > 0)
                {
                    issues.Add($"eksik olgu: {string.Join(", ", problem.MissingFacts)}");
                }

                if (problem.ForbiddenFound.Count > 0)
                {
                    issues.Add($"yasak ifade: {string.Join(", ", problem.ForbiddenFound)}");
                }

                report.AppendLine(Tr, $"| {problem.Sample.Id} | {Cell(string.Join("; ", issues))} | {Cell(problem.Answer.Answer)} |");
            }
        }

        report.AppendLine();
    }

    private static void WriteLatency(StringBuilder report, RetrievalRun shipped, AnswerRun answers)
    {
        // Question embeddings are cached in the first configuration trial; for the measurement, calls greater than 0 (those that actually reached the model) are taken.
        var embedding = CachingEmbeddingGenerator.QuestionEmbeddingMs.Order().ToList();
        var search = shipped.Observations.Select(o => o.SearchMs).ToList();
        var generated = answers.Observations.Where(o => o.Answer.Diagnostics.GenerationMs > 0).ToList();

        report.AppendLine("## 5. Gecikme");
        report.AppendLine();
        report.AppendLine("Tek istek, sıralı çalıştırma. Ollama sunucusu RagLLM ile ortak olduğu için değerler gürültülüdür; ilk çağrı modelin belleğe yüklenmesini içerebilir.");
        report.AppendLine();
        report.AppendLine("| Adım | n | p50 | p95 | En yüksek |");
        report.AppendLine("|---|---|---|---|---|");
        report.AppendLine(Tr, $"| Soru gömme (`bge-m3`) | {embedding.Count} | {Latency(embedding)} |");
        report.AppendLine(Tr, $"| Vektör araması (SQL Server) | {search.Count} | {Latency(search)} |");
        report.AppendLine(Tr, $"| Cevap üretme (`{answers.ChatModel}`) | {generated.Count} | {Latency([.. generated.Select(o => o.Answer.Diagnostics.GenerationMs)])} |");
        report.AppendLine(Tr, $"| Uçtan uca, model çağrılan sorular | {generated.Count} | {Latency([.. generated.Select(o => o.TotalMs)])} |");
        report.AppendLine(Tr, $"| Belge gömme (içe aktarma, {shipped.FirstIngestion.ChunksEmbedded} parça) | 1 | toplam {shipped.FirstIngestion.EmbeddingMs} ms | | |");
        report.AppendLine();
    }

    private static void WriteTranscript(StringBuilder report, AnswerRun answers)
    {
        report.AppendLine("## 6. Ek: tüm sorular ve cevaplar");
        report.AppendLine();
        report.AppendLine("| Örnek | Firma | Soru | Cevap | Kaynaklar | Benzerlik | Süre |");
        report.AppendLine("|---|---|---|---|---|---|---|");

        foreach (var item in answers.Observations)
        {
            var sources = item.Answer.Sources.Count == 0
                ? "-"
                : string.Join("<br>", item.Answer.Sources.Select(source => $"{source.FileName} / {source.Section}"));
            var answer = item.Answer.Answered ? item.Answer.Answer : $"_(reddedildi: {item.Answer.Diagnostics.RefusedBy})_ {item.Answer.Answer}";

            report.AppendLine(Tr, $"| {item.Sample.Id} | {item.Sample.Company ?? "-"} | {Cell(item.Sample.Question)} | {Cell(answer)} | {Cell(sources)} | {item.Answer.Diagnostics.BestSimilarity:0.000} | {item.TotalMs} ms |");
        }

        report.AppendLine();
    }

    private static string Stats(List<RetrievalObservation> observations)
    {
        var values = observations.Select(o => o.BestSimilarity ?? 0).Order().ToList();

        return values.Count == 0
            ? "- | - | -"
            : string.Create(Tr, $"{values[0]:0.000} | {values[values.Count / 2]:0.000} | {values[^1]:0.000}");
    }

    private static string Latency(List<long> values) =>
        values.Count == 0
            ? "- | - | -"
            : string.Create(Tr, $"{RetrievalMetrics.Percentile(values, 50)} ms | {RetrievalMetrics.Percentile(values, 95)} ms | {values.Max()} ms");

    private static double Ratio(int part, int whole) => whole == 0 ? 0 : part / (double)whole;

    private static string Percent(double ratio) => (ratio * 100).ToString("0.0", Tr) + "%";

    /// <summary>Collapses text destined for a table cell onto a single line and escapes the "|" character.</summary>
    private static string Cell(string text) =>
        text.Replace("\r", string.Empty, StringComparison.Ordinal).Replace("\n", " ", StringComparison.Ordinal).Replace("|", "\\|", StringComparison.Ordinal);
}
