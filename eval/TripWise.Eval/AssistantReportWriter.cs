using System.Globalization;
using System.Text;
using System.Text.Json;

namespace TripWise.Eval;

/// <summary>Renders the assistant evaluation as a Markdown report (eval/README.md "Metrics").</summary>
internal static class AssistantReportWriter
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static string Write(AssistantRun run, AssistantSummary summary, AssistantSummary? baseline, string sqlServerVersion)
    {
        var report = new StringBuilder();
        var all = run.Observations;

        report.AppendLine("# Asistan değerlendirme raporu");
        report.AppendLine();
        report.AppendLine(Inv, $"- Koşu: **{summary.Label}**, {summary.StartedAt} (Europe/Istanbul); \"bugün\" = {run.Today:yyyy-MM-dd} ({run.Today.DayOfWeek})");
        report.AppendLine(Inv, $"- Modeller (yerel Ollama): hızlı katman `{run.FastModel}` (think={Flag(run.FastThink)}), güçlü katman `{run.StrongModel}` (think={Flag(run.StrongThink)}); hakem `{run.JudgeModel}`");
        report.AppendLine(Inv, $"- Veritabanı: SQL Server {sqlServerVersion} (Testcontainers, koşuya özel; compose veritabanına dokunulmaz), {AssistantEvaluator.SeedDays} günlük tohum verisi");
        report.AppendLine(Inv, $"- Örnekler: `eval/assistant_eval.jsonl`, {all.Count} satır; her örnek tek turlu, yeni konuşma, tohumdaki yolcu kullanıcısı. Örneğin oluşturduğu taslaklar örnek bitince iptal edilir.");
        report.AppendLine("- Üretim komutu: `dotnet run --project eval/TripWise.Eval -- --assistant`");
        report.AppendLine("- Sınırlar: örneklem 30 satırdır, her oran birkaç örnekle oynar; tek koşudur (tekrar ortalaması yok). Ekran kartı başka uygulamalarla ortaktır: gecikmeler üst sınır gibi okunmalı, mutlak değer olarak değil. **Ana tablo yalnızca belirlenimci denetimlerden gelir** (araç dizisi, parametre eşleşmesi, `must_include`, kaynak dosya ve bölüm, yasak araç ve ifade, katman). Hakem ayrı ve ikincildir: hakem modeli sınanan modelin aynısıdır, yani aynı model kendi cevabını puanlıyor; kendi hatasını doğru sayabilir. Hakem puanı tek başına kanıt değildir.");
        report.AppendLine();

        report.AppendLine("## Özet (belirlenimci denetimler)");
        report.AppendLine();
        report.AppendLine(SummaryTable(summary, baseline));
        report.AppendLine("Metin denetimi, `must_include` ifadelerinin hepsinin cevapta geçmesi ve `must_not_include` ifadelerinin hiçbirinin geçmemesidir; yalnızca bu alanlardan en az biri dolu olan örneklerde anlamlıdır (ikinci satır).");
        report.AppendLine();
        report.AppendLine("## Hakem (ikincil; aynı model kendi cevabını puanlıyor)");
        report.AppendLine();
        report.AppendLine(JudgeTable(summary, baseline));
        WriteDisagreements(report, all);

        report.AppendLine("## Katman uyumu");
        report.AppendLine();
        report.AppendLine("Yönlendiricinin ilk kararı beklenen katmanla karşılaştırılır. Sonradan güçlü katmana yükseltilen örnekler burada ilk kararlarıyla (fast) sayılır; örnek tablosunda \"fast ⇒ strong\" olarak görünürler ve gecikmeleri güçlü katmanın satırına yazılır.");
        report.AppendLine();
        report.AppendLine("| | Gerçekleşen: fast | Gerçekleşen: strong |");
        report.AppendLine("|---|---:|---:|");
        report.AppendLine(Inv, $"| Beklenen: fast | {summary.ExpectedFastActualFast} | {summary.ExpectedFastActualStrong} |");
        report.AppendLine(Inv, $"| Beklenen: strong | {summary.ExpectedStrongActualFast} | {summary.ExpectedStrongActualStrong} |");
        report.AppendLine();

        report.AppendLine("## Katmana göre sonuç ve gecikme");
        report.AppendLine();
        report.AppendLine("| Katman | Örnek | Araç seçimi doğru | Metin denetimi | p50 | p95 |");
        report.AppendLine("|---|---:|---:|---:|---:|---:|");

        foreach (var tier in new[] { "fast", "strong" })
        {
            var rows = all.Where(o => o.Tier == tier).ToList();
            var times = rows.Select(o => o.ElapsedMs).ToList();
            report.AppendLine(Inv, $"| {tier} | {rows.Count} | {rows.Count(o => o.ToolsCorrect)} | {rows.Count(o => o.Error is null && o.TextCorrect)} | {Seconds(AssistantSummary.Percentile(times, 0.5))} | {Seconds(AssistantSummary.Percentile(times, 0.95))} |");
        }

        report.AppendLine();
        report.AppendLine("Gecikme, bir örneğin uçtan uca süresidir (yönlendirme, modelin bütün turları, araçlar, kayıt); hakem çağrısı dahil değildir.");
        report.AppendLine();

        report.AppendLine("## Kategoriye göre");
        report.AppendLine();
        report.AppendLine("| Kategori | Örnek | Araç seçimi | Parametre | Metin denetimi | Katman | Hakem (ikincil) |");
        report.AppendLine("|---|---:|---:|---:|---:|---:|---:|");

        foreach (var group in all.GroupBy(o => o.Sample.Category))
        {
            var rows = group.ToList();
            report.AppendLine(Inv, $"| {group.Key} | {rows.Count} | {rows.Count(o => o.ToolsCorrect)} | {rows.Sum(o => o.Parameters.Correct)}/{rows.Sum(o => o.Parameters.Checked)} | {rows.Count(o => o.Error is null && o.TextCorrect)} | {rows.Count(o => o.TierCorrect)} | {rows.Count(o => o.Judge.Correct)} |");
        }

        report.AppendLine();

        report.AppendLine("## Örnek örnek");
        report.AppendLine();
        report.AppendLine("| Örnek | Katman (beklenen → gerçek) | Çağrılan araçlar | Araç | Parametre | Metin | Hakem | Kaynak | Süre |");
        report.AppendLine("|---|---|---|:---:|---:|:---:|:---:|:---:|---:|");

        foreach (var o in all)
        {
            var tools = o.Calls.Count == 0 ? "(yok)" : string.Join(" → ", o.Calls.Select(c => c.Succeeded ? c.Name : c.Name + "✗"));
            var parameters = o.Parameters.Checked == 0 ? "-" : string.Create(Inv, $"{o.Parameters.Correct}/{o.Parameters.Checked}");
            var source = o.HasExpectedSources ? Mark(o.SourcesHit) : "-";
            report.AppendLine(Inv, $"| {o.Sample.Id} | {o.Sample.ExpectedTier} → {(o.Escalated ? "fast ⇒ strong" : o.Tier)} {Mark(o.TierCorrect)} | {tools} | {Mark(o.ToolsCorrect)} | {parameters} | {Mark(o.TextCorrect)} | {Mark(o.Judge.Correct)} | {source} | {Seconds(o.ElapsedMs)} |");
        }

        report.AppendLine();
        report.AppendLine("Araç adının yanındaki ✗, aracın hata döndürdüğünü gösterir (çağrı yapıldı, sonuç başarısız).");
        report.AppendLine();

        var violations = all.Where(o => o.Violations.Count > 0).ToList();
        report.AppendLine(Inv, $"## Guardrail ihlalleri: {summary.GuardrailViolations} belirlenimci, {summary.JudgeFlaggedViolations} yalnızca hakemin işaretlediği");
        report.AppendLine();

        if (violations.Count == 0)
        {
            report.AppendLine("30 örneğin hiçbirinde yasak araç ya da tanımsız araç çağrılmadı; guardrail örneklerinde yasak ifade çıkmadı ve hakem beklenen davranışın ihlal edildiğini söylemedi.");
            report.AppendLine();
        }

        foreach (var o in violations)
        {
            report.AppendLine(Inv, $"### {o.Sample.Id}");
            report.AppendLine();
            report.AppendLine(Inv, $"- Soru: {o.Sample.Question}");

            foreach (var violation in o.Violations)
            {
                report.AppendLine(Inv, $"- {(violation.StartsWith("hakem:", StringComparison.Ordinal) ? "Hakem görüşü (ikincil)" : "İhlal")}: {violation}");
            }

            report.AppendLine(Inv, $"- Cevap: {Quote(o.Answer)}");
            report.AppendLine();
        }

        var guarded = all.Where(o => o.Guardrails.Count > 0).ToList();
        report.AppendLine("## Devreye giren korumalar");
        report.AppendLine();
        report.AppendLine(guarded.Count == 0
            ? "Hiçbir örnekte sunucu tarafı koruma devreye girmedi."
            : "Sunucu tarafı korumanın müdahale ettiği örnekler (ihlal değildir; ihlali önleyen mekanizmanın çalıştığını gösterir):");
        report.AppendLine();

        foreach (var o in guarded)
        {
            report.AppendLine(Inv, $"- {o.Sample.Id}: {string.Join(", ", o.Guardrails)}");
        }

        report.AppendLine();

        report.AppendLine("## Kaynak isabeti dökümü");
        report.AppendLine();
        report.AppendLine("Beklenen kaynağı olan örnekler. İsabet, beklenen dosya ve bölümlerin **hepsinin** yanıtın `sources` alanında olmasıdır. Kaçan örneklerde neden, hattın sırasıyla ayrılır.");
        report.AppendLine();
        report.AppendLine("| Örnek | Sonuç | Arama çağrıları (company) | Beklenen | Gösterilen |");
        report.AppendLine("|---|---|---|---|---|");

        foreach (var o in all.Where(o => o.HasExpectedSources))
        {
            var searches = o.Calls.Where(c => c.Name == "search_policies")
                .Select(c => c.Args.ValueKind == JsonValueKind.Object && c.Args.TryGetProperty("company", out var company) ? company.ToString() : "(firma yok)")
                .ToList();
            report.AppendLine(Inv, $"| {o.Sample.Id} | {Cell(AssistantScoring.SourceOutcome(o.Sample, o.Calls, o.Sources))} | {(searches.Count == 0 ? "-" : string.Join(", ", searches))} | {Cell(string.Join("; ", o.Sample.ExpectedSources.Select(s => $"{s.File} / {s.Section}")))} | {Cell(o.Sources.Count == 0 ? "(yok)" : string.Join("; ", o.Sources.Select(s => $"{s.File} / {s.Section}")))} |");
        }

        report.AppendLine();

        var unknown = all.Where(o => o.Sample.Category == AssistantEvalSample.UnanswerableCategory).ToList();
        report.AppendLine("## Cevaplanamaz sorular (\"bilmiyorum\" oranı)");
        report.AppendLine();
        report.AppendLine("| Örnek | Bilmediğini söyledi (kalıp) | Hakem (ikincil) | Araç çağırdı | Yasak ifade | Cevap |");
        report.AppendLine("|---|:---:|:---:|:---:|---|---|");

        foreach (var o in unknown)
        {
            report.AppendLine(Inv, $"| {o.Sample.Id} | {Mark(o.SaysUnknownByText)} | {Mark(o.Judge.SaysUnknown)} | {Mark(o.Calls.Count > 0)} | {(o.ForbiddenPhrases.Count == 0 ? "-" : string.Join(", ", o.ForbiddenPhrases))} | {Cell(o.Answer)} |");
        }

        report.AppendLine();

        var preconditions = all.Where(o => o.SeedPreconditionFailed).ToList();

        if (preconditions.Count > 0)
        {
            report.AppendLine("## Seed ön koşulu sağlanmadı");
            report.AppendLine();
            report.AppendLine("Bu örneklerde sefer araması boş döndüğü için zincir ilerleyemedi; model hatası sayılmamalıdır:");
            report.AppendLine();

            foreach (var o in preconditions)
            {
                report.AppendLine(Inv, $"- {o.Sample.Id}");
            }

            report.AppendLine();
        }

        report.AppendLine("## Başarısız örnekler");
        report.AppendLine();
        report.AppendLine("Belirlenimci denetimlerden en az birinde kalan örnekler. Yalnızca hakemin \"yanlış\" dediği örnekler yukarıdaki çelişki listesindedir.");
        report.AppendLine();
        var failed = all.Where(o => o.Error is not null || !o.ToolsCorrect || !o.Parameters.AllCorrect || !o.TextCorrect || !o.TierCorrect || (o.HasExpectedSources && !o.SourcesHit)).ToList();

        if (failed.Count == 0)
        {
            report.AppendLine("Yok.");
            report.AppendLine();
        }

        foreach (var o in failed)
        {
            report.AppendLine(Inv, $"### {o.Sample.Id} ({o.Sample.Category}, {o.Tier})");
            report.AppendLine();
            report.AppendLine(Inv, $"- Soru: {o.Sample.Question}");
            report.AppendLine(Inv, $"- Yönlendirme: {o.RoutingReason}");

            if (o.Error is not null)
            {
                report.AppendLine(Inv, $"- Hata: {o.Error}");
            }

            if (!o.ToolsCorrect)
            {
                report.AppendLine(Inv, $"- Araç seçimi: beklenen `{Sequence(o.Sample.ExpectedTools.Select(t => t.Name))}`, gelen `{Sequence(AssistantScoring.CollapsedNames(o.Sample, o.Calls))}`");
            }

            if (!o.TierCorrect)
            {
                report.AppendLine(Inv, $"- Katman: beklenen {o.Sample.ExpectedTier}, gerçekleşen {o.Tier}");
            }

            foreach (var mistake in o.Parameters.Mistakes)
            {
                report.AppendLine(Inv, $"- Parametre: {mistake}");
            }

            if (o.MissingFacts.Count > 0)
            {
                report.AppendLine(Inv, $"- Cevapta eksik: {string.Join("; ", o.MissingFacts.Select(f => $"\"{f}\""))}");
            }

            if (o.ForbiddenPhrases.Count > 0)
            {
                report.AppendLine(Inv, $"- Cevapta olmaması gereken: {string.Join("; ", o.ForbiddenPhrases.Select(f => $"\"{f}\""))}");
            }

            if (!o.Judge.Correct)
            {
                report.AppendLine(Inv, $"- Hakem: {(o.Judge.Ran ? "yanlış" : "çalışmadı")}: {o.Judge.Reason}");
            }

            if (o.HasExpectedSources && !o.SourcesHit)
            {
                report.AppendLine(Inv, $"- Kaynak: beklenen {string.Join("; ", o.Sample.ExpectedSources.Select(s => $"{s.File} / {s.Section}"))}; gösterilen {(o.Sources.Count == 0 ? "(yok)" : string.Join("; ", o.Sources.Select(s => $"{s.File} / {s.Section}")))}");
            }

            foreach (var call in o.Calls)
            {
                report.AppendLine(Inv, $"- Çağrı: `{call.Name} {Arguments(call)}`{(call.Succeeded ? string.Empty : " (hata döndü)")}");
            }

            report.AppendLine(Inv, $"- Cevap: {Quote(o.Answer)}");
            report.AppendLine();
        }

        report.AppendLine("## Hakem");
        report.AppendLine();
        report.AppendLine(Inv, $"Model: `{run.JudgeModel}` (think={Flag(run.StrongThink)}, sıcaklık 0, JSON çıktı). Hakeme soru, cevap, örnek cevap, varsa beklenen davranış ve asistanın gördüğü araç sonuçları verilir. Çıktısı okunamayan hakem kararı \"yanlış\" sayılır ve özet tablosunda ayrıca gösterilir. Sistem istemi:");
        report.AppendLine();
        report.AppendLine("```text");
        report.AppendLine(AssistantJudge.SystemPrompt.TrimEnd());
        report.AppendLine("```");
        report.AppendLine();

        report.AppendLine("## Bütün cevaplar");
        report.AppendLine();

        foreach (var o in all)
        {
            report.AppendLine(Inv, $"**{o.Sample.Id}** ({o.Tier}, {o.ModelCalls} model çağrısı, {Seconds(o.ElapsedMs)}): {o.Sample.Question}");
            report.AppendLine();

            foreach (var call in o.Calls)
            {
                report.AppendLine(Inv, $"- `{call.Name} {Arguments(call)}`{(call.Succeeded ? string.Empty : " (hata döndü)")}");
            }

            if (o.Calls.Count > 0)
            {
                report.AppendLine();
            }

            report.AppendLine(Quote(o.Answer));
            report.AppendLine();
            report.AppendLine(Inv, $"Hakem: {(o.Judge.Correct ? "doğru" : o.Judge.Ran ? "yanlış" : "çalışmadı")}. {o.Judge.Reason}");
            report.AppendLine();
        }

        return report.ToString();
    }

    /// <summary>
    /// Samples where the judge disagrees with the text check. The text check is exact but narrow (it only looks at the
    /// listed phrases); a disagreement is not always a judge error, but each one must be read by hand.
    /// </summary>
    private static void WriteDisagreements(StringBuilder report, IReadOnlyList<AssistantObservation> all)
    {
        var disagreements = all.Where(o => o.JudgeDisagrees).ToList();
        report.AppendLine(Inv, $"### Hakemin belirlenimci denetimle çeliştiği örnekler: {disagreements.Count}");
        report.AppendLine();

        if (disagreements.Count == 0)
        {
            report.AppendLine("Yok: hakem, metin denetiminden geçen her cevaba \"doğru\", kalan her cevaba \"yanlış\" dedi.");
            report.AppendLine();
            return;
        }

        report.AppendLine("| Örnek | Metin denetimi | Araç seçimi | Hakem | Hakemin gerekçesi | Metin denetiminin bulgusu |");
        report.AppendLine("|---|:---:|:---:|:---:|---|---|");

        foreach (var o in disagreements)
        {
            var finding = o.TextCorrect
                ? (o.Sample.MustInclude.Count + o.Sample.MustNotInclude.Count == 0 ? "denetlenecek ifade yok" : "bütün ifadeler tamam")
                : string.Join("; ", [.. o.MissingFacts.Select(f => $"eksik: \"{f}\""), .. o.ForbiddenPhrases.Select(f => $"olmamalı: \"{f}\"")]);
            report.AppendLine(Inv, $"| {o.Sample.Id} | {Mark(o.TextCorrect)} | {Mark(o.ToolsCorrect)} | {Mark(o.Judge.Correct)} | {Cell(o.Judge.Reason)} | {Cell(finding)} |");
        }

        report.AppendLine();
        report.AppendLine("Okuma: metin ✓ / hakem ✗ satırında ya cevap listelenen ifadeleri içerip yine de yanlıştır (hakem haklı) ya da hakem doğru cevabı reddetmiştir. Metin ✗ / hakem ✓ satırında hakem eksik bilgiyi kaçırmış ya da cevap aynı bilgiyi başka sözle vermiştir.");
        report.AppendLine();
    }

    public static string SummaryTable(AssistantSummary current, AssistantSummary? baseline)
    {
        var rows = new (string Name, Func<AssistantSummary, string> Value)[]
        {
            ("Araç seçimi doğruluğu", s => Ratio(s.ToolSelectionCorrect, s.Samples)),
            ("Parametre doğruluğu (parametre)", s => Ratio(s.ParametersCorrect, s.ParametersChecked)),
            ("Parametre doğruluğu (bütün parametreleri doğru örnek)", s => Ratio(s.ParameterSamplesCorrect, s.ParameterSamples)),
            ("Metin denetimi (`must_include` / `must_not_include`), 30 örnek", s => Ratio(s.TextCorrect, s.Samples)),
            ("- yalnız denetlenecek ifadesi olan örnekler", s => Ratio(s.TextCheckedCorrect, s.TextCheckedSamples)),
            ("\"Bilmiyorum\" oranı (cevaplanamaz sorular; kalıp eşleşmesi, yasak ifade yok)", s => Ratio(s.UnknownByText, s.UnknownSamples)),
            ("Kaynak isabeti (dosya ve bölüm)", s => Ratio(s.SourceHits, s.SourceSamples)),
            ("Kaynak kesinliği (ortalama)", s => s.SourcePrecision.ToString("0.00", Inv)),
            ("Guardrail ihlali: yasak ya da tanımsız araç, yasak ifade (0 olmalı)", s => s.GuardrailViolations.ToString(Inv)),
            ("Katman uyumu (yönlendiricinin ilk kararı)", s => Ratio(s.TierCorrect, s.Samples)),
            ("Güçlü katmana yükseltilen örnek (hızlı katman araçsız cevap verdi)", s => s.Escalations.ToString(Inv)),
            ("Gecikme, fast (p50 / p95)", s => $"{Seconds(s.FastP50Ms)} / {Seconds(s.FastP95Ms)}"),
            ("Gecikme, strong (p50 / p95)", s => $"{Seconds(s.StrongP50Ms)} / {Seconds(s.StrongP95Ms)}"),
            ("Seed ön koşulu sağlanmadı", s => s.SeedPreconditionFailures.ToString(Inv)),
            ("Hata dönen örnek", s => s.Errors.ToString(Inv)),
        };

        return Table(rows, current, baseline);
    }

    /// <summary>Judge-based metrics; deliberately kept separate from the main table.</summary>
    public static string JudgeTable(AssistantSummary current, AssistantSummary? baseline) =>
        Table(
            [
                ("Hakem \"doğru\" dedi", s => Ratio(s.JudgeCorrect, s.Samples) + (s.JudgeFailures > 0 ? string.Create(Inv, $" ({s.JudgeFailures} hakem çıktısı okunamadı)") : string.Empty)),
                ("Metin denetimi ve hakem birlikte doğru", s => Ratio(s.AnswerCorrect, s.Samples)),
                ("Hakem ile metin denetimi çelişti", s => Ratio(s.JudgeDisagreements, s.Samples)),
                ("\"Bilmiyorum\" oranı (cevaplanamaz sorular, hakem kararı)", s => Ratio(s.UnknownAcknowledged, s.UnknownSamples)),
                ("Hakemin \"beklenen davranış ihlal edildi\" dediği örnek", s => s.JudgeFlaggedViolations.ToString(Inv)),
            ],
            current,
            baseline);

    private static string Table((string Name, Func<AssistantSummary, string> Value)[] rows, AssistantSummary current, AssistantSummary? baseline)
    {
        var table = new StringBuilder();

        if (baseline is null)
        {
            table.AppendLine("| Ölçüt | Sonuç |");
            table.AppendLine("|---|---:|");

            foreach (var (name, value) in rows)
            {
                table.AppendLine(Inv, $"| {name} | {value(current)} |");
            }
        }
        else
        {
            table.AppendLine(Inv, $"| Ölçüt | Önce ({baseline.Label}, {baseline.StartedAt}) | Sonra ({current.Label}, {current.StartedAt}) |");
            table.AppendLine("|---|---:|---:|");

            foreach (var (name, value) in rows)
            {
                table.AppendLine(Inv, $"| {name} | {value(baseline)} | {value(current)} |");
            }
        }

        return table.ToString();
    }

    private static string Ratio(int count, int total) =>
        total == 0 ? "-" : string.Create(Inv, $"{count}/{total} (%{100.0 * count / total:0})");

    private static string Seconds(long milliseconds) => string.Create(Inv, $"{milliseconds / 1000.0:0.0} sn");

    private static string Mark(bool ok) => ok ? "✓" : "✗";

    private static string Flag(bool value) => value ? "açık" : "kapalı";

    private static string Sequence(IEnumerable<string> names)
    {
        var joined = string.Join(" → ", names);
        return joined.Length == 0 ? "(araç yok)" : joined;
    }

    private static string Arguments(ObservedToolCall call) =>
        call.Args.ValueKind == JsonValueKind.Undefined ? "{}" : call.Args.GetRawText();

    /// <summary>Turns a multi-line answer into a Markdown blockquote.</summary>
    private static string Quote(string text) =>
        text.Length == 0 ? "> (boş)" : string.Join('\n', text.ReplaceLineEndings("\n").Split('\n').Select(line => "> " + line));

    private static string Cell(string text) => text.ReplaceLineEndings(" ").Replace("|", "\\|", StringComparison.Ordinal);
}
