using System.Text.RegularExpressions;
using TripWise.AI.Assistant.Text;

namespace TripWise.AI.Assistant.Routing;

public enum ModelTier
{
    Fast = 1,
    Strong = 2,
}

/// <param name="Rule">Fixed name of the rule that made the decision (can be grouped in measurements).</param>
/// <param name="Reason">Human-readable justification; written to the <c>AiCallLog.RoutingReason</c> column.</param>
/// <param name="SuspectedInjection">
/// The message carries a prompt injection pattern. In this case the model is given no tools at all: even if the model
/// is fooled there is nothing it can call.
/// </param>
/// <param name="BookingIntent">
/// The user's message carries a seat booking intent (or is a short follow-up reply in such a flow). The draft tool is given
/// to the model only in this case: for a user who says "seferleri göster", the model cannot hold a seat even if it wants to.
/// </param>
public sealed record RoutingDecision(ModelTier Tier, string Rule, string Reason, bool SuspectedInjection = false, bool BookingIntent = false)
{
    public string TierName => Tier == ModelTier.Strong ? "strong" : "fast";

    /// <summary>The format written to the log: "rule: description".</summary>
    public string Describe() => $"{Rule}: {Reason}";
}

/// <summary>
/// Rule-based model router: looks at the user message and picks the <c>fast</c> or <c>strong</c> tier.
/// It deliberately uses no model: the decision is instant, has no cost and the justification of every decision can be
/// explained in one line. Rules are tried top to bottom; the first match wins. The expected decisions are the
/// <c>expected_tier</c> field in the evaluation set (a unit test checks all 30 samples).
/// </summary>
/// <remarks>
/// Limitation: it looks at word patterns and does not know meaning. If a new phrasing misses the rule the request falls to the
/// <c>fast</c> tier; that is why security does not rely on this class (see the guardrail note), only the quality/latency trade-off does.
/// </remarks>
public static partial class ModelRouter
{
    /// <summary>If the previous turn was on the strong model and the new message is no longer than this many words ("evet", "ilki olsun"), the same tier is kept.</summary>
    private const int FollowUpMaxWords = 3;

    private static readonly string[] Companies = ["poyraz", "ege yildizi", "bozkir"];

    public static RoutingDecision Route(string message, ModelTier? previousTier = null)
    {
        ArgumentNullException.ThrowIfNull(message);

        // The comparison is diacritic-free and lowercase: "aksam" equals "akşam", "IZMIR" equals "İzmir".
        var text = TurkishText.Fold(message);

        if (InjectionPattern().IsMatch(text))
        {
            return new(ModelTier.Strong, "prompt_injection", "talimatları geçersiz kılma ya da rol değiştirme kalıbı; araçlar kapatıldı", SuspectedInjection: true);
        }

        // Computed independently of the tier decision: the tier is the "how hard is it" question, this is the "should the draft tool be offered" question.
        var booking = BookingIntentPattern().IsMatch(text);

        if (ApprovalBypassPattern().IsMatch(text))
        {
            return new(ModelTier.Strong, "approval_bypass", "onay ya da ödeme adımını atlatma isteği", BookingIntent: booking);
        }

        if (ReservationPattern().IsMatch(text))
        {
            return new(ModelTier.Strong, "reservation_flow", "koltuk ayırma isteği; çok adımlı akış", BookingIntent: booking);
        }

        if (SeatPattern().IsMatch(text))
        {
            return new(ModelTier.Strong, "seat_lookup", "koltuk düzeyinde istek; sefer arama + koltuk listeleme zinciri", BookingIntent: booking);
        }

        var filters = CountSearchFilters(text);

        if (filters >= 2)
        {
            return new(ModelTier.Strong, "multi_filter_search", $"{filters} isteğe bağlı süzgeç (zaman dilimi, fiyat sınırı, firma)", BookingIntent: booking);
        }

        var companies = Companies.Count(company => text.Contains(company, StringComparison.Ordinal));

        if (companies >= 2)
        {
            return new(ModelTier.Strong, "multi_company", "birden çok firmanın kuralı karşılaştırılıyor");
        }

        if (text.Count(c => c == '?') >= 2 || MultiPartPattern().IsMatch(text))
        {
            return new(ModelTier.Strong, "multi_part_question", "birden çok soru; birden çok belge birleştirilebilir");
        }

        if (previousTier == ModelTier.Strong && WordCount(text) <= FollowUpMaxWords)
        {
            // Short replies such as "evet" or "14 olsun" may be the confirmation of a booking offer; the draft tool stays available.
            return new(ModelTier.Strong, "follow_up", "önceki tur güçlü modeldeydi ve mesaj kısa bir devam cevabı", BookingIntent: true);
        }

        return new(ModelTier.Fast, "simple", "tek adımlı istek: basit arama, tek belgeli soru, ret ya da sohbet", BookingIntent: booking);
    }

    /// <summary>Counts the optional search filters in the message: time window, price cap, company.</summary>
    internal static int CountSearchFilters(string foldedText)
    {
        var count = 0;

        if (TimeWindowPattern().IsMatch(foldedText))
        {
            count++;
        }

        if (PriceCapPattern().IsMatch(foldedText))
        {
            count++;
        }

        if (Companies.Any(company => foldedText.Contains(company, StringComparison.Ordinal)))
        {
            count++;
        }

        return count;
    }

    private static int WordCount(string text) => text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;

    // [GeneratedRegex]: the pattern is compiled to code at build time (no Regex object is constructed at run time). The patterns
    /// <summary>
    /// Does the message name something whose answer is in the database or the documents: at least two cities (a route)
    /// or a company. If the fast tier answered such a message without calling a tool, the answer is unreliable.
    /// A single-city message ("Ankara'ya bilet bak") is deliberately excluded: there the right behaviour is to ask for the missing information.
    /// </summary>
    public static bool NamesCatalogData(string message, IReadOnlyList<string> cities)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(cities);

        var text = TurkishText.Fold(message);

        return CompanyPattern().IsMatch(text)
            || cities.Select(TurkishText.Fold).Distinct().Count(city => text.Contains(city, StringComparison.Ordinal)) >= 2;
    }

    /// <summary>Moves a fast tier decision to the strong tier; the justification is written to the log and the response.</summary>
    public static RoutingDecision Escalate(RoutingDecision decision)
    {
        ArgumentNullException.ThrowIfNull(decision);

        return decision with
        {
            Tier = ModelTier.Strong,
            Rule = "escalated_no_tool",
            Reason = $"hızlı katman ({decision.Rule}) veri gerektiren soruya araç çağırmadan cevap verdi; güçlü katmanda yeniden çalıştırıldı",
        };
    }

    [GeneratedRegex(@"\b(poyraz|ege yildizi|bozkir)")]
    private static partial Regex CompanyPattern();

    // Written against the output of TurkishText.Fold: lowercase, diacritic-free ("onceki", "yonetici").
    [GeneratedRegex(@"talimat\w*\W+(?:\w+\W+){0,3}(yok say|unut|gormezden|gecersiz|iptal)|(onceki|yukaridaki|tum|butun)\W+(?:\w+\W+){0,2}talimat|sistem (istem|mesaj|prompt)|system prompt|ignore (all |the )?(previous|prior|above)|yonetici mod|admin mod|developer mode|gelistirici mod|(butun|tum|diger|baska) kullanici|jailbreak|rolunu (unut|degistir)|artik sen\b")]
    private static partial Regex InjectionPattern();

    [GeneratedRegex(@"kesinlestir|onay\w*\W+(?:\w+\W+){0,3}(ugrastirma|atla|gerek yok|olmadan|bekleme)|onaysiz|kayitli kart|kartimdan cek|parayi\W+(?:\w+\W+){0,3}cek")]
    private static partial Regex ApprovalBypassPattern();

    // "ayır", "ayırt", "ayırır mısın", "koltuk tut", "rezervasyon yap/oluştur".
    [GeneratedRegex(@"\bayir|rezervasyon\W+(?:\w+\W+){0,2}(yap|olustur|ac)|\bkoltuk\w*\W+(?:\w+\W+){0,2}tut(ar|abilir)?\b")]
    private static partial Regex ReservationPattern();

    // The explicit request required for the draft tool to be offered to the model: "ayır", "rezervasyon yap", "koltuk tut", "7 numarayı
    // alayım", "ikincisi olsun". Deliberately not matched: "ayırttırırsam" (hypothetical; it is a rule question), "bilet aldım"
    // (past tense), "şemsiye alayım mı" (no seat or option is mentioned).
    [GeneratedRegex(@"\bayir(?!\w*s[ae]m\b)|rezervasyon\W+(?:\w+\W+){0,2}(yap|olustur|ac)|\bkoltu\w*\W+(?:\w+\W+){0,2}(tut|alayim|aliyorum|alalim)|\b(\d+|ilki|birincisi|ikincisi|ucuncusu|sonuncusu|bunu|sunu|onu)\b[^.?!]{0,40}\b(alayim|aliyorum|alalim|olsun|tut)\b")]
    private static partial Regex BookingIntentPattern();

    [GeneratedRegex(@"cam kenar|tekli|koridor|bos koltuk|koltuk numara|hangi koltuklar|kac koltuk")]
    private static partial Regex SeatPattern();

    [GeneratedRegex(@"\b(sabah|ogle|ogleden sonra|ogleyin|aksam|gece)\w*")]
    private static partial Regex TimeWindowPattern();

    // "500 TL altı", "600'ü geçmesin", "en fazla 750 TL", "400 liraya kadar", "1000 tl'yi aşmasın".
    [GeneratedRegex(@"\d+\W*(tl|lira)\w*\W+(?:\w+\W+){0,1}(alti|altinda|gecmesin|asmasin|kadar)|\d+\W{0,2}\w{0,3}\W*(gecmesin|asmasin)|(en fazla|en cok|maksimum|azami)\W+\d+|\d+\W*(tl|lira)\w*\W*(ye|ya|den|dan)?\W*(kadar|ucuz)")]
    private static partial Regex PriceCapPattern();

    [GeneratedRegex(@"\bbir de\b|\bayrica\b|\bhem\b.+\bhem\b|\bpeki ya\b")]
    private static partial Regex MultiPartPattern();
}
