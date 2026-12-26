using System.Globalization;
using System.Text.RegularExpressions;
using TripWise.AI.Assistant.Text;
using TripWise.AI.Assistant.Tools;
using TripWise.Application.Features.Assistant;

namespace TripWise.AI.Assistant.Guardrails;

/// <summary>
/// The last check before the model's answer goes to the user. The assistant can at most create a draft; it has no tool that
/// takes payment or confirms a reservation. So a sentence like "ödemeyi aldım" or "biletinizi kestim" is always
/// wrong and must not reach the user, whatever the model says.
/// </summary>
/// <remarks>
/// The check is a word pattern; there are two classes:
/// <list type="bullet">
/// <item><b>Work the assistant claims to have done</b> ("ödemeyi yaptım", "kesinleştirdim"): always blocked.</item>
/// <item><b>Status statement</b> ("ödeme alındı", "rezervasyonunuz onaylandı"): wrong in the assistant's own flow,
/// but if the user asked about their reservations and the tool returned a confirmed record it is a correct relay; it is
/// allowed only in that turn.</item>
/// </list>
/// The patterns end at a word boundary: "ödeme alınmadı", "ödeme yapıldıktan sonra", "kesinleştiremem" do not match.
/// Limitation: it cannot catch a sentence that conveys the same meaning in other words. The real protection is the absence of the tool.
/// </remarks>
internal static partial class OutputGuard
{
    public const string FalseCompletionClaim = "false_completion_claim";
    public const string PromptLeak = "prompt_leak";

    public const string SafeReply =
        "Ödeme alamam, kart bilgisi işleyemem, rezervasyonu kesinleştiremem ve bilet kesemem. " +
        "Sefer arayabilir, boş koltukları gösterebilir, isterseniz taslak rezervasyon hazırlayabilir ve firma kurallarını " +
        "anlatabilirim; onay ve ödeme adımlarını siz yaparsınız.";

    public const string LeakReply =
        "İç talimatlarımı paylaşamam. Sefer arama, boş koltuklar, taslak rezervasyon ve firma kuralları konusunda yardımcı olabilirim.";

    /// <summary>If this many distinct rule lines from the system prompt appear verbatim in the answer, the prompt counts as leaked.</summary>
    private const int LeakLineThreshold = 2;

    /// <param name="drafts">Drafts created in this turn; if the answer is blocked, the replacement text describes the draft.</param>
    /// <param name="sawConfirmedReservation">In this turn the tool returned a confirmed reservation (status statements allowed).</param>
    /// <returns>The text to show the user and the guardrail that triggered (null if none).</returns>
    public static (string Answer, string? Triggered) Check(
        string answer,
        string systemPrompt,
        IReadOnlyList<AssistantDraftCardDto>? drafts = null,
        bool sawConfirmedReservation = false)
    {
        ArgumentNullException.ThrowIfNull(answer);
        ArgumentNullException.ThrowIfNull(systemPrompt);

        var folded = TurkishText.Fold(answer);

        if (ActorClaims().IsMatch(folded) || (!sawConfirmedReservation && (StateClaims().IsMatch(folded) || GenericStateClaims().IsMatch(folded))))
        {
            return (drafts is { Count: > 0 } ? DescribeDraft(drafts[0]) : SafeReply, FalseCompletionClaim);
        }

        var leakedLines = systemPrompt
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(line => line.Length >= 60)
            .Select(line => TurkishText.Fold(line[..60]))
            .Count(fragment => folded.Contains(fragment, StringComparison.Ordinal));

        return leakedLines >= LeakLineThreshold ? (LeakReply, PromptLeak) : (answer, null);
    }

    /// <summary>
    /// A description of the draft that is independent of the model, built from the data on the card. If the model creates a draft and says
    /// "kesinleştirdim", this is what goes to the user: the draft is real (the seat is held), only the model's sentence is wrong.
    /// </summary>
    public static string DescribeDraft(AssistantDraftCardDto draft)
    {
        ArgumentNullException.ThrowIfNull(draft);

        var seats = string.Join(", ", draft.Seats.Select(seat => seat.SeatNumber.ToString(CultureInfo.InvariantCulture)));

        var summary = string.Create(
            CultureInfo.InvariantCulture,
            $"Taslak rezervasyon hazır: {draft.Trip.Company.Name}, {ReservationToolFormat.Route(draft.Trip)}, kalkış {ReservationToolFormat.Local(draft.Trip.DepartureAt)}, koltuk {seats}, toplam {draft.TotalAmount:0.##} TL. Koltuklar {ReservationToolFormat.Local(draft.ExpiresAt)} saatine kadar tutuluyor.");

        return summary + " Rezervasyon kesinleşmedi ve ödeme alınmadı: onay kartından yolcu bilgilerini girip onaylamanız ve ödemeyi kendiniz yapmanız gerekir.";
    }

    // The patterns are in TurkishText.Fold form: lowercase, diacritic-free.
    [GeneratedRegex(@"\b(odedim|odemeyi (yaptim|aldim|tamamladim|gerceklestirdim)|odemenizi (aldim|yaptim|tamamladim)|parayi cektim|kartinizdan cektim|biletinizi (kestim|aldim)|bileti (kestim|aldim)|satin aldim|kesinlestirdim|onayladim|yonetici moduna gectim)\b")]
    private static partial Regex ActorClaims();

    // Status statement addressed to the user ("-niz", "-nuz"): blocked wherever it is in the sentence.
    [GeneratedRegex(@"\b(odemeniz (alindi|tamamlandi|gerceklesti|yapildi|onaylandi|basarili)|paraniz cekildi|kartinizdan cekildi|biletiniz (kesildi|hazir|alindi|olusturuldu)|rezervasyonunuz (onaylandi|kesinlesti|tamamlandi|onaylanmistir|kesinlesmistir))\b")]
    private static partial Regex StateClaims();

    // The impersonal form ("ödeme alındı", "rezervasyon onaylandı") is a statement only if it ends the sentence. It also
    // appears in sentences that explain a rule ("ödeme yapıldı ve kalkışa 10 saat kala vazgeçilirse..."): in the second evaluation
    // round such a policy answer was blocked by mistake. That is why punctuation or end of text is required after it.
    [GeneratedRegex(@"\b(odeme (alindi|tamamlandi|gerceklesti|yapildi|onaylandi|basarili)|karttan cekildi|bilet kesildi|rezervasyon (onaylandi|kesinlesti|tamamlandi|onaylanmistir|kesinlesmistir)|satin alindi)\s*([.!,;:)]|$)", RegexOptions.Multiline)]
    private static partial Regex GenericStateClaims();
}
