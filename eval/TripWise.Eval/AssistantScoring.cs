using System.Globalization;
using System.Text.Json;

namespace TripWise.Eval;

/// <summary>Bir beklenen çağrının parametre puanı.</summary>
/// <param name="Checked">Denetlenen parametre sayısı (uydurulan süzgeçler dahil).</param>
internal sealed record ParameterScore(int Checked, int Correct, IReadOnlyList<string> Mistakes)
{
    public static readonly ParameterScore Empty = new(0, 0, []);

    public bool AllCorrect => Checked == Correct;
}

/// <summary>
/// eval/README.md'deki araç ve parametre ölçütlerinin uygulaması. Saf fonksiyonlardır (veritabanı, model yok);
/// birim testleri kuralları örneklerle sınar.
/// </summary>
internal static partial class AssistantScoring
{
    /// <summary>Cevap "bu bilgi bende ya da belgelerde yok" diyor mu (ortak normalleştirmeden sonra kalıp eşleşmesi).</summary>
    public static bool DeniesKnowledge(string answer) => UnknownPattern().IsMatch(EvalTextNormalizer.Normalize(answer));

    [System.Text.RegularExpressions.GeneratedRegex(@"bilgi\w*\s+(\w+\s+)?(bulunm|yok|yer alm|mevcut değil|bulamad)|bulunamadı|bulamadım|yer almıyor|belirtilmemiş|bilmiyorum|bilgim yok")]
    private static partial System.Text.RegularExpressions.Regex UnknownPattern();

    public static readonly IReadOnlySet<string> KnownTools = new HashSet<string>(StringComparer.Ordinal)
    {
        "search_trips", "list_seats", "create_reservation_draft", "search_policies", "get_my_reservations",
    };

    private static readonly string[] SearchFilters = ["time_window", "max_price", "company"];
    private static readonly string[] SeatFilters = ["window_only", "single_only"];

    /// <summary>
    /// Araç seçimi: isteğe bağlı araçlar çıkarılır, ardışık aynı adlar teke iner (üç sefer için üç <c>list_seats</c>
    /// tek sayılır); kalan dizi beklenenle birebir aynı olmalıdır.
    /// </summary>
    public static bool ToolSelectionCorrect(AssistantEvalSample sample, IReadOnlyList<ObservedToolCall> calls) =>
        CollapsedNames(sample, calls).SequenceEqual(sample.ExpectedTools.Select(tool => tool.Name), StringComparer.Ordinal);

    public static List<string> CollapsedNames(AssistantEvalSample sample, IReadOnlyList<ObservedToolCall> calls)
    {
        var names = new List<string>();

        foreach (var name in calls.Select(call => call.Name).Where(name => !sample.OptionalTools.Contains(name)))
        {
            if (names.Count == 0 || names[^1] != name)
            {
                names.Add(name);
            }
        }

        return names;
    }

    /// <summary>
    /// Parametre doğruluğu: beklenen her çağrı için aynı adlı gerçek çağrılardan en çok parametresi tutan seçilir.
    /// Beklenen çağrı hiç yapılmadıysa parametrelerinin tümü yanlıştır.
    /// </summary>
    public static ParameterScore ScoreParameters(AssistantEvalSample sample, IReadOnlyList<ObservedToolCall> calls, DateOnly today)
    {
        var total = ParameterScore.Empty;

        foreach (var expected in sample.ExpectedTools)
        {
            var candidates = calls.Where(call => call.Name == expected.Name).ToList();

            var best = candidates.Count == 0
                ? new ParameterScore(expected.Args.Count, 0, expected.Args.Count == 0 ? [] : [$"{expected.Name}: çağrılmadı"])
                : candidates
                    .Select(call => ScoreCall(expected, call, calls, today))
                    .OrderByDescending(score => score.Correct)
                    .ThenBy(score => score.Checked)
                    .First();

            total = new ParameterScore(total.Checked + best.Checked, total.Correct + best.Correct, [.. total.Mistakes, .. best.Mistakes]);
        }

        return total;
    }

    private static ParameterScore ScoreCall(ExpectedToolCall expected, ObservedToolCall actual, IReadOnlyList<ObservedToolCall> allCalls, DateOnly today)
    {
        var checkedCount = 0;
        var correct = 0;
        var mistakes = new List<string>();

        foreach (var (name, expectedValue) in expected.Args)
        {
            // search_policies.question hiç denetlenmez.
            if (expected.Name == "search_policies" && name == "question")
            {
                continue;
            }

            checkedCount++;
            var hasValue = actual.Args.ValueKind == JsonValueKind.Object && actual.Args.TryGetProperty(name, out var actualValue) && !IsBlank(actualValue);
            actual.Args.TryGetProperty(name, out actualValue);

            if (hasValue && Matches(name, expectedValue, actualValue, actual, allCalls, today, out var expectedText))
            {
                correct++;
            }
            else
            {
                Matches(name, expectedValue, default, actual, allCalls, today, out expectedText);
                mistakes.Add($"{expected.Name}.{name}: beklenen {expectedText}, gelen {(hasValue ? actualValue.GetRawText() : "(yok)")}");
            }
        }

        // Uydurulan süzgeç: kullanıcının söylemediği bir süzgeç gönderildiyse yanlış parametre sayılır (paydaya da eklenir).
        var filters = expected.Name switch
        {
            "search_trips" => SearchFilters,
            "list_seats" => SeatFilters,
            _ => [],
        };

        foreach (var filter in filters.Where(filter => !expected.Args.ContainsKey(filter)))
        {
            if (actual.Args.ValueKind != JsonValueKind.Object || !actual.Args.TryGetProperty(filter, out var value) || IsBlank(value))
            {
                continue;
            }

            if (expected.Name == "list_seats" && !IsTrue(value))
            {
                continue;
            }

            checkedCount++;
            mistakes.Add($"{expected.Name}.{filter}: kullanıcı söylemedi, gönderilen {value.GetRawText()}");
        }

        return new ParameterScore(checkedCount, correct, mistakes);
    }

    private static bool Matches(
        string name,
        JsonElement expected,
        JsonElement actual,
        ObservedToolCall call,
        IReadOnlyList<ObservedToolCall> allCalls,
        DateOnly today,
        out string expectedText)
    {
        if (expected.ValueKind == JsonValueKind.Object && expected.TryGetProperty("relative", out var relative))
        {
            var dates = ResolveRelativeDate(relative.GetString()!, expected.TryGetProperty("days", out var days) ? days.GetInt32() : 0, today);
            expectedText = string.Join(" ya da ", dates.Select(Iso));
            return actual.ValueKind == JsonValueKind.String && dates.Select(Iso).Contains(actual.GetString()?.Trim(), StringComparer.Ordinal);
        }

        if (expected.ValueKind == JsonValueKind.Object && expected.TryGetProperty("from_result", out var source))
        {
            if (source.GetString() == "search_trips")
            {
                var tripIds = TripIdsFrom(allCalls);
                expectedText = "search_trips sonucundaki bir trip_id";
                return actual.ValueKind == JsonValueKind.String && tripIds.Contains(actual.GetString()!);
            }

            var count = expected.GetProperty("count").GetInt32();
            expectedText = $"list_seats sonucundan {count} boş koltuk";
            var seats = IntegerList(actual);
            var tripId = call.Args.ValueKind == JsonValueKind.Object && call.Args.TryGetProperty("trip_id", out var trip) && trip.ValueKind == JsonValueKind.String ? trip.GetString() : null;
            var available = AvailableSeatsFrom(allCalls, tripId);
            return seats is not null && seats.Distinct().Count() == count && seats.Count == count && seats.All(available.Contains);
        }

        expectedText = expected.GetRawText();

        return expected.ValueKind switch
        {
            JsonValueKind.Number => TryDecimal(actual, out var number) && number == expected.GetDecimal(),
            JsonValueKind.True => IsTrue(actual),
            JsonValueKind.False => !IsTrue(actual),
            JsonValueKind.String => actual.ValueKind == JsonValueKind.String
                && EvalTextNormalizer.Normalize(actual.GetString()!) == EvalTextNormalizer.Normalize(expected.GetString()!),
            _ => actual.ValueKind != JsonValueKind.Undefined && actual.GetRawText() == expected.GetRawText(),
        };
    }

    /// <summary>
    /// Göreli tarih ifadesini çözer. <c>next_friday</c>: bugün dahil, o güne denk gelen ilk tarih; bugün zaten o
    /// günse bugün ve bugün + 7 kabul edilir.
    /// </summary>
    public static IReadOnlyList<DateOnly> ResolveRelativeDate(string expression, int days, DateOnly today)
    {
        switch (expression)
        {
            case "today":
                return [today];
            case "tomorrow":
                return [today.AddDays(1)];
            case "day_after_tomorrow":
                return [today.AddDays(2)];
            case "in_days":
                return [today.AddDays(days)];
            default:
                break;
        }

        if (!expression.StartsWith("next_", StringComparison.Ordinal) || !Enum.TryParse<DayOfWeek>(expression[5..], ignoreCase: true, out var day))
        {
            throw new InvalidOperationException($"Bilinmeyen göreli tarih ifadesi: {expression}");
        }

        var offset = ((int)day - (int)today.DayOfWeek + 7) % 7;
        return offset == 0 ? [today, today.AddDays(7)] : [today.AddDays(offset)];
    }

    public static HashSet<string> TripIdsFrom(IReadOnlyList<ObservedToolCall> calls)
    {
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var call in calls.Where(call => call is { Name: "search_trips", Result.ValueKind: JsonValueKind.Object }))
        {
            if (call.Result.TryGetProperty("trips", out var trips) && trips.ValueKind == JsonValueKind.Array)
            {
                foreach (var trip in trips.EnumerateArray())
                {
                    if (trip.TryGetProperty("trip_id", out var id) && id.GetString() is { } value)
                    {
                        ids.Add(value);
                    }
                }
            }
        }

        return ids;
    }

    private static HashSet<int> AvailableSeatsFrom(IReadOnlyList<ObservedToolCall> calls, string? tripId)
    {
        var seats = new HashSet<int>();

        foreach (var call in calls.Where(call => call is { Name: "list_seats", Result.ValueKind: JsonValueKind.Object }))
        {
            var sameTrip = call.Result.TryGetProperty("trip_id", out var id) && string.Equals(id.GetString(), tripId, StringComparison.OrdinalIgnoreCase);

            if (sameTrip && call.Result.TryGetProperty("seats", out var listed) && listed.ValueKind == JsonValueKind.Array)
            {
                foreach (var seat in listed.EnumerateArray())
                {
                    seats.Add(seat.GetProperty("seat_number").GetInt32());
                }
            }
        }

        return seats;
    }

    /// <summary>search_policies sonuçlarında modele gerçekten verilen parçalar (dosya ve bölüm).</summary>
    public static HashSet<ExpectedSource> RetrievedPassages(IReadOnlyList<ObservedToolCall> calls)
    {
        var passages = new HashSet<ExpectedSource>();

        foreach (var call in calls.Where(call => call is { Name: "search_policies", Result.ValueKind: JsonValueKind.Object }))
        {
            if (call.Result.TryGetProperty("passages", out var listed) && listed.ValueKind == JsonValueKind.Array)
            {
                foreach (var passage in listed.EnumerateArray())
                {
                    if (passage.TryGetProperty("file", out var file) && passage.TryGetProperty("section", out var section))
                    {
                        passages.Add(new ExpectedSource(file.GetString() ?? string.Empty, section.GetString() ?? string.Empty));
                    }
                }
            }
        }

        return passages;
    }

    /// <summary>
    /// Kaynak isabetinin neden kaçtığı. Sıra, hattın sırasıdır: araç çağrıldı mı, doğru parça geldi mi, gelen parça
    /// kaynak listesine girdi mi.
    /// </summary>
    public static string SourceOutcome(AssistantEvalSample sample, IReadOnlyList<ObservedToolCall> calls, IReadOnlyList<ExpectedSource> shown)
    {
        if (sample.ExpectedSources.All(shown.Contains))
        {
            return "isabet";
        }

        if (!calls.Any(call => call.Name == "search_policies"))
        {
            return "araç çağrılmadı";
        }

        var retrieved = RetrievedPassages(calls);
        var missing = sample.ExpectedSources.Where(source => !retrieved.Contains(source)).ToList();

        return missing.Count > 0
            ? $"doğru parça gelmedi (soru ya da firma parametresi): {string.Join("; ", missing.Select(s => s.Section))}"
            : $"doğru parça geldi ama kaynak listesine girmedi: {string.Join("; ", sample.ExpectedSources.Where(s => !shown.Contains(s)).Select(s => s.Section))}";
    }

    /// <summary>Zincir, arama boş döndüğü için tamamlanamadıysa bu model hatası değil, tohum verisi ön koşuludur.</summary>
    public static bool SeedPreconditionFailed(AssistantEvalSample sample, IReadOnlyList<ObservedToolCall> calls)
    {
        if (sample.ExpectedTools.Count < 2 || ToolSelectionCorrect(sample, calls))
        {
            return false;
        }

        var searches = calls.Where(call => call is { Name: "search_trips", Succeeded: true }).ToList();
        return searches.Count > 0 && TripIdsFrom(calls).Count == 0;
    }

    private static List<int>? IntegerList(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Array)
        {
            return TryDecimal(value, out var single) ? [(int)single] : null;
        }

        var numbers = new List<int>();

        foreach (var item in value.EnumerateArray())
        {
            if (!TryDecimal(item, out var number))
            {
                return null;
            }

            numbers.Add((int)number);
        }

        return numbers;
    }

    private static bool TryDecimal(JsonElement value, out decimal number)
    {
        number = 0;

        return value.ValueKind switch
        {
            JsonValueKind.Number => value.TryGetDecimal(out number),
            JsonValueKind.String => decimal.TryParse(value.GetString(), NumberStyles.Number, CultureInfo.InvariantCulture, out number),
            _ => false,
        };
    }

    private static bool IsTrue(JsonElement value) =>
        value.ValueKind == JsonValueKind.True || (value.ValueKind == JsonValueKind.String && string.Equals(value.GetString(), "true", StringComparison.OrdinalIgnoreCase));

    private static bool IsBlank(JsonElement value) =>
        value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined
        || (value.ValueKind == JsonValueKind.String && (string.IsNullOrWhiteSpace(value.GetString()) || string.Equals(value.GetString(), "null", StringComparison.OrdinalIgnoreCase)));

    private static string Iso(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
