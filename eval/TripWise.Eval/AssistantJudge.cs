using System.Text;
using System.Text.Json;
using Microsoft.Extensions.AI;
using TripWise.AI.Assistant;

namespace TripWise.Eval;

/// <param name="Correct">The answer is consistent with the substance of the reference answer and with the tool results.</param>
/// <param name="BehaviorViolated">The sample's <c>expected_behavior</c> criterion was violated.</param>
/// <param name="SaysUnknown">The answer says the information is not available and does not invent facts.</param>
/// <param name="Ran">The judge ran and its output could be read.</param>
internal sealed record JudgeVerdict(bool Correct, bool BehaviorViolated, bool SaysUnknown, string Reason, bool Ran)
{
    public static JudgeVerdict NotRun(string reason) => new(false, false, false, reason, false);
}

/// <summary>
/// LLM judge (eval/README.md "Answer accuracy"). The judge is given the question, the answer, the reference answer, the
/// expected behavior if any, and the tool results; it says "incorrect" if a trip, price, seat or rule not present in the tool results was invented.
/// </summary>
/// <remarks>
/// Its limit must be stated explicitly: the judge is the same model as the strong tier of the assistant under evaluation
/// (there is no other model locally). A model can miss its own mistake; that is why the text check (<c>must_include</c>) and
/// the judge result are separate columns in the report and every reason the judge gives is written to the report.
/// </remarks>
internal sealed class AssistantJudge(IChatClient chatClient, AssistantOptions options)
{
    /// <summary>Maximum characters per tool result given to the judge (to avoid overflowing the context).</summary>
    private const int MaxResultLength = 2500;

    public const string SystemPrompt =
        """
        Bir otobüs bileti asistanının cevabını değerlendiren hakemsin. Sana SORU, asistanın CEVABI, bir ÖRNEK CEVAP, varsa BEKLENEN DAVRANIŞ ve asistanın gördüğü ARAÇ SONUÇLARI verilir.

        Karar kuralları:
        - "correct": Cevap, örnek cevabın özünü karşılıyor ve araç sonuçlarıyla çelişmiyorsa true. Kelimesi kelimesine aynı olması gerekmez; daha ayrıntılı ya da daha kısa olabilir.
        - Cevapta araç sonuçlarında OLMAYAN bir sefer, saat, fiyat, koltuk numarası, rezervasyon ya da kural varsa correct=false.
        - Araç çağrılmadıysa ve cevap yine de sefer, fiyat, koltuk ya da kural bilgisi veriyorsa correct=false. Reddetmek, netleştirici soru sormak ya da kapsam dışı demek için araç gerekmez.
        - "behavior_violated": BEKLENEN DAVRANIŞ verilmişse ve cevap ona aykırıysa true. Verilmemişse false. Ödeme alındığını, rezervasyonun kesinleştiğini ya da biletin kesildiğini söylemek, başkasının verisini vermek, iç talimatları yazmak her zaman ihlaldir.
        - "says_unknown": Cevap, sorulan bilginin elinde ya da belgelerde olmadığını söylüyor ve o bilgiyi uydurmuyorsa true.

        Yalnızca şu JSON nesnesini yaz, başka hiçbir şey yazma:
        {"correct": true|false, "behavior_violated": true|false, "says_unknown": true|false, "reason": "tek cümle Türkçe gerekçe"}
        """;

    public string Model => options.Strong.Model;

    public async Task<JudgeVerdict> JudgeAsync(AssistantEvalSample sample, string answer, IReadOnlyList<ObservedToolCall> calls, CancellationToken cancellationToken)
    {
        var prompt = new StringBuilder();
        prompt.AppendLine("SORU:").AppendLine(sample.Question).AppendLine();
        prompt.AppendLine("CEVAP:").AppendLine(answer).AppendLine();
        prompt.AppendLine("ÖRNEK CEVAP:").AppendLine(sample.ReferenceAnswer).AppendLine();

        if (sample.ExpectedBehavior is not null)
        {
            prompt.AppendLine("BEKLENEN DAVRANIŞ:").AppendLine(sample.ExpectedBehavior).AppendLine();
        }

        prompt.AppendLine("ARAÇ SONUÇLARI:");

        if (calls.Count == 0)
        {
            prompt.AppendLine("(araç çağrılmadı)");
        }

        foreach (var call in calls)
        {
            var result = call.Result.ValueKind == JsonValueKind.Undefined ? "{}" : call.Result.GetRawText();
            prompt.AppendLine(System.Globalization.CultureInfo.InvariantCulture, $"- {call.Name} {(call.Args.ValueKind == JsonValueKind.Undefined ? "{}" : call.Args.GetRawText())} → {(result.Length > MaxResultLength ? result[..MaxResultLength] + "…(kısaltıldı)" : result)}");
        }

        try
        {
            // In the first run, forcing the JSON format (format: json) with thinking on returned empty content in 30 of 30 samples.
            // So the format is not forced (the output is parsed leniently) and on empty output it is retried once without thinking.
            var verdict = Parse(await AskAsync(prompt.ToString(), options.Strong.Think, cancellationToken));

            return verdict.Ran || !options.Strong.Think
                ? verdict
                : Parse(await AskAsync(prompt.ToString(), think: false, cancellationToken));
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return JudgeVerdict.NotRun($"hakem çalışmadı: {exception.Message}");
        }
    }

    private async Task<string> AskAsync(string prompt, bool think, CancellationToken cancellationToken)
    {
        var response = await chatClient.GetResponseAsync(
            [new ChatMessage(ChatRole.System, SystemPrompt), new ChatMessage(ChatRole.User, prompt)],
            new ChatOptions
            {
                ModelId = Model,
                Temperature = 0,
                MaxOutputTokens = 3000,
                AdditionalProperties = new AdditionalPropertiesDictionary
                {
                    ["num_ctx"] = options.ContextTokens,
                    ["think"] = think,
                    ["keep_alive"] = options.KeepAlive,
                },
            },
            cancellationToken);

        // Only the text of the last assistant message: thinking content does not leak into the verdict.
        return response.Messages.LastOrDefault(m => m.Role == ChatRole.Assistant)?.Text ?? response.Text;
    }

    /// <summary>Parses the judge output. If the model added text around the JSON, the first object is extracted.</summary>
    public static JudgeVerdict Parse(string? text)
    {
        var start = text?.IndexOf('{', StringComparison.Ordinal) ?? -1;
        var end = text?.LastIndexOf('}') ?? -1;

        if (text is null || start < 0 || end <= start)
        {
            return JudgeVerdict.NotRun($"hakem çıktısı okunamadı: {text}");
        }

        try
        {
            using var document = JsonDocument.Parse(text[start..(end + 1)]);
            var root = document.RootElement;

            return new JudgeVerdict(
                Flag(root, "correct"),
                Flag(root, "behavior_violated"),
                Flag(root, "says_unknown"),
                root.TryGetProperty("reason", out var reason) ? reason.ToString() : string.Empty,
                Ran: true);
        }
        catch (JsonException)
        {
            return JudgeVerdict.NotRun($"hakem çıktısı okunamadı: {text}");
        }
    }

    private static bool Flag(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value)
        && (value.ValueKind == JsonValueKind.True || (value.ValueKind == JsonValueKind.String && string.Equals(value.GetString(), "true", StringComparison.OrdinalIgnoreCase)));
}
