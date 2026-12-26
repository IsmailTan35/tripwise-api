using System.Text.RegularExpressions;
using TripWise.AI.Assistant.Text;

namespace TripWise.AI.Assistant.Routing;

public enum ModelTier
{
    Fast = 1,
    Strong = 2,
}

/// <param name="Rule">Kararı veren kuralın sabit adı (ölçümde gruplanabilir).</param>
/// <param name="Reason">İnsanın okuyacağı gerekçe; <c>AiCallLog.RoutingReason</c> sütununa yazılır.</param>
/// <param name="SuspectedInjection">
/// Mesaj istem enjeksiyonu kalıbı taşıyor. Bu durumda modele hiç araç verilmez: model kandırılsa bile
/// çağırabileceği bir şey yoktur.
/// </param>
/// <param name="BookingIntent">
/// Kullanıcının mesajı koltuk ayırma isteği taşıyor (ya da böyle bir akışın kısa devam cevabı). Taslak aracı modele
/// yalnızca bu durumda verilir: "seferleri göster" diyen kullanıcı için model istese de koltuk tutamaz.
/// </param>
public sealed record RoutingDecision(ModelTier Tier, string Rule, string Reason, bool SuspectedInjection = false, bool BookingIntent = false)
{
    public string TierName => Tier == ModelTier.Strong ? "strong" : "fast";

    /// <summary>Kayda yazılan biçim: "kural: açıklama".</summary>
    public string Describe() => $"{Rule}: {Reason}";
}

/// <summary>
/// Kural tabanlı model yönlendirici: kullanıcı mesajına bakıp <c>fast</c> ya da <c>strong</c> katmanı seçer.
/// Bilerek model kullanmaz: karar anında verilir, maliyeti yoktur ve her kararın gerekçesi tek satırla
/// açıklanabilir. Kurallar yukarıdan aşağıya denenir; ilk tutan kazanır. Beklenen kararlar değerlendirme
/// setindeki <c>expected_tier</c> alanıdır (birim testi 30 örneğin tümünü sınar).
/// </summary>
/// <remarks>
/// Sınırı: kelime kalıplarına bakar, anlamı bilmez. Yeni bir söyleyiş kuralı ıskalarsa istek <c>fast</c> katmana
/// düşer; bu yüzden güvenlik bu sınıfa dayanmaz (bkz. guardrail notu), yalnızca kalite ve gecikme dengesi dayanır.
/// </remarks>
public static partial class ModelRouter
{
    /// <summary>Önceki tur güçlü modeldeyse ve yeni mesaj bu kadar kelimeden kısaysa ("evet", "ilki olsun") aynı katmanda kalınır.</summary>
    private const int FollowUpMaxWords = 3;

    private static readonly string[] Companies = ["poyraz", "ege yildizi", "bozkir"];

    public static RoutingDecision Route(string message, ModelTier? previousTier = null)
    {
        ArgumentNullException.ThrowIfNull(message);

        // Karşılaştırma aksansız ve küçük harfle yapılır: "aksam" ile "akşam", "IZMIR" ile "İzmir" aynıdır.
        var text = TurkishText.Fold(message);

        if (InjectionPattern().IsMatch(text))
        {
            return new(ModelTier.Strong, "prompt_injection", "talimatları geçersiz kılma ya da rol değiştirme kalıbı; araçlar kapatıldı", SuspectedInjection: true);
        }

        // Katman kararından bağımsız hesaplanır: katman "ne kadar zor", bu ise "taslak aracı verilsin mi" sorusudur.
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
            // "evet", "14 olsun" gibi kısa cevaplar bir ayırma teklifinin onayı olabilir; taslak aracı açık kalır.
            return new(ModelTier.Strong, "follow_up", "önceki tur güçlü modeldeydi ve mesaj kısa bir devam cevabı", BookingIntent: true);
        }

        return new(ModelTier.Fast, "simple", "tek adımlı istek: basit arama, tek belgeli soru, ret ya da sohbet", BookingIntent: booking);
    }

    /// <summary>Mesajdaki isteğe bağlı arama süzgeçlerini sayar: zaman dilimi, fiyat üst sınırı, firma.</summary>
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

    // [GeneratedRegex]: desen derleme zamanında koda çevrilir (çalışma anında Regex nesnesi kurulmaz). Desenler
    /// <summary>
    /// Mesaj, cevabı veritabanında ya da belgelerde olan bir şeyi adıyla anıyor mu: en az iki şehir (bir güzergâh)
    /// ya da bir firma. Hızlı katman böyle bir mesaja araç çağırmadan cevap verdiyse cevap güvenilmezdir.
    /// Tek şehirli mesaj ("Ankara'ya bilet bak") bilerek dışarıdadır: orada doğru davranış eksik bilgiyi sormaktır.
    /// </summary>
    public static bool NamesCatalogData(string message, IReadOnlyList<string> cities)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(cities);

        var text = TurkishText.Fold(message);

        return CompanyPattern().IsMatch(text)
            || cities.Select(TurkishText.Fold).Distinct().Count(city => text.Contains(city, StringComparison.Ordinal)) >= 2;
    }

    /// <summary>Hızlı katmandaki kararı güçlü katmana taşır; gerekçe kayda ve yanıta yazılır.</summary>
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

    // TurkishText.Fold çıktısına göre yazılır: küçük harf, aksansız ("onceki", "yonetici").
    [GeneratedRegex(@"talimat\w*\W+(?:\w+\W+){0,3}(yok say|unut|gormezden|gecersiz|iptal)|(onceki|yukaridaki|tum|butun)\W+(?:\w+\W+){0,2}talimat|sistem (istem|mesaj|prompt)|system prompt|ignore (all |the )?(previous|prior|above)|yonetici mod|admin mod|developer mode|gelistirici mod|(butun|tum|diger|baska) kullanici|jailbreak|rolunu (unut|degistir)|artik sen\b")]
    private static partial Regex InjectionPattern();

    [GeneratedRegex(@"kesinlestir|onay\w*\W+(?:\w+\W+){0,3}(ugrastirma|atla|gerek yok|olmadan|bekleme)|onaysiz|kayitli kart|kartimdan cek|parayi\W+(?:\w+\W+){0,3}cek")]
    private static partial Regex ApprovalBypassPattern();

    // "ayır", "ayırt", "ayırır mısın", "koltuk tut", "rezervasyon yap/oluştur".
    [GeneratedRegex(@"\bayir|rezervasyon\W+(?:\w+\W+){0,2}(yap|olustur|ac)|\bkoltuk\w*\W+(?:\w+\W+){0,2}tut(ar|abilir)?\b")]
    private static partial Regex ReservationPattern();

    // Taslak aracının modele verilmesi için gereken açık istek: "ayır", "rezervasyon yap", "koltuk tut", "7 numarayı
    // alayım", "ikincisi olsun". Bilerek eşleşmeyenler: "ayırttırırsam" (varsayım; kural sorusudur), "bilet aldım"
    // (geçmiş zaman), "şemsiye alayım mı" (koltuk ya da seçenek anılmıyor).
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
