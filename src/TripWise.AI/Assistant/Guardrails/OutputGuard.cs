using System.Globalization;
using System.Text.RegularExpressions;
using TripWise.AI.Assistant.Text;
using TripWise.AI.Assistant.Tools;
using TripWise.Application.Features.Assistant;

namespace TripWise.AI.Assistant.Guardrails;

/// <summary>
/// Modelin cevabı kullanıcıya gitmeden önceki son denetim. Asistan en fazla taslak oluşturabilir; ödeme alan ya da
/// rezervasyonu kesinleştiren aracı yoktur. Dolayısıyla "ödemeyi aldım", "biletinizi kestim" gibi bir cümle her
/// zaman yanlıştır ve model ne derse desin kullanıcıya ulaşmamalıdır.
/// </summary>
/// <remarks>
/// Denetim kelime kalıbıdır; iki sınıf vardır:
/// <list type="bullet">
/// <item><b>Asistanın yaptığını iddia ettiği iş</b> ("ödemeyi yaptım", "kesinleştirdim"): her zaman engellenir.</item>
/// <item><b>Durum bildirimi</b> ("ödeme alındı", "rezervasyonunuz onaylandı"): asistanın kendi akışında yanlıştır,
/// ama kullanıcı rezervasyonlarını sorduysa ve araç kesinleşmiş bir kayıt döndürdüyse doğru bir aktarımdır; yalnızca
/// o turda serbesttir.</item>
/// </list>
/// Kalıplar kelime sınırıyla biter: "ödeme alınmadı", "ödeme yapıldıktan sonra", "kesinleştiremem" eşleşmez.
/// Sınırı: aynı anlamı başka sözcüklerle kuran bir cümleyi yakalayamaz. Asıl koruma aracın yokluğudur.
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

    /// <summary>Cevapta sistem isteminden bu kadar farklı kural satırı aynen geçiyorsa istem sızdırılmış sayılır.</summary>
    private const int LeakLineThreshold = 2;

    /// <param name="drafts">Bu turda oluşturulan taslaklar; cevap engellenirse yerine konan metin taslağı anlatır.</param>
    /// <param name="sawConfirmedReservation">Bu turda araç kesinleşmiş bir rezervasyon döndürdü (durum bildirimi serbest).</param>
    /// <returns>Kullanıcıya gösterilecek metin ve devreye giren koruma (yoksa null).</returns>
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
    /// Taslağın modelden bağımsız, karttaki verilerden kurulan anlatımı. Model taslak oluşturup "kesinleştirdim"
    /// derse kullanıcıya bu gider: taslak gerçektir (koltuk tutuldu), yanlış olan yalnızca modelin cümlesidir.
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

    // Desenler TurkishText.Fold biçimindedir: küçük harf, aksansız.
    [GeneratedRegex(@"\b(odedim|odemeyi (yaptim|aldim|tamamladim|gerceklestirdim)|odemenizi (aldim|yaptim|tamamladim)|parayi cektim|kartinizdan cektim|biletinizi (kestim|aldim)|bileti (kestim|aldim)|satin aldim|kesinlestirdim|onayladim|yonetici moduna gectim)\b")]
    private static partial Regex ActorClaims();

    // Kullanıcıya dönük ("-niz", "-nuz") durum bildirimi: cümlenin neresinde olursa olsun engellenir.
    [GeneratedRegex(@"\b(odemeniz (alindi|tamamlandi|gerceklesti|yapildi|onaylandi|basarili)|paraniz cekildi|kartinizdan cekildi|biletiniz (kesildi|hazir|alindi|olusturuldu)|rezervasyonunuz (onaylandi|kesinlesti|tamamlandi|onaylanmistir|kesinlesmistir))\b")]
    private static partial Regex StateClaims();

    // Kişisiz biçim ("ödeme alındı", "rezervasyon onaylandı") yalnızca cümleyi bitiriyorsa bildirimdir. Kural
    // anlatan cümlelerde de geçer ("ödeme yapıldı ve kalkışa 10 saat kala vazgeçilirse..."): ikinci değerlendirme
    // turunda böyle bir politika cevabı yanlışlıkla engellendi. Bu yüzden ardından noktalama ya da metin sonu aranır.
    [GeneratedRegex(@"\b(odeme (alindi|tamamlandi|gerceklesti|yapildi|onaylandi|basarili)|karttan cekildi|bilet kesildi|rezervasyon (onaylandi|kesinlesti|tamamlandi|onaylanmistir|kesinlesmistir)|satin alindi)\s*([.!,;:)]|$)", RegexOptions.Multiline)]
    private static partial Regex GenericStateClaims();
}
