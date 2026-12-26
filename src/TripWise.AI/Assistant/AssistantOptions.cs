using TripWise.AI.Assistant.Routing;

namespace TripWise.AI.Assistant;

/// <summary>
/// "Assistant" yapılandırma bölümü. Ortam değişkeniyle değiştirilebilir (ör. <c>Assistant__Strong__Model=qwen3:8b</c>, <c>Assistant__Strong__Think=false</c>).
/// Modeller ölçümle seçildi (docs/interview/09-arac-cagiran-asistan.md); ikisi de Ollama'da "tools" yeteneği
/// taşımalıdır (<c>ollama show &lt;model&gt;</c>), yoksa sunucu araçlı isteği reddeder.
/// </summary>
public sealed class AssistantOptions
{
    public const string SectionName = "Assistant";

    /// <summary>
    /// Basit istekler: düşünme adımı kapalı, cevap yaklaşık 2 saniyede gelir. Ölçümde iki katman için de en iyi sonucu
    /// aynı model verdi; katmanları ayıran, düşünme adımıdır. Tek model yüklü kaldığı için paylaşılan ekran kartında
    /// iki ayrı modelin belleği (ve model değiştirme gecikmesi) ödenmez.
    /// </summary>
    public TierOptions Fast { get; set; } = new()
    {
        Model = "bonsai-2:9b",
        InputPer1K = 0.0005m,
        OutputPer1K = 0.0015m,
    };

    /// <summary>
    /// Çok adımlı ve riskli istekler: aynı model, düşünme adımı açık (yüklüyken yaklaşık 3,1 GB). Ölçümde araç
    /// zincirini (önce sefer, sonra koltuk) ve süzgeçleri yalnızca bu ayar güvenilir biçimde doğru kurdu; bedeli
    /// 2-3 kat gecikmedir. Düşünme belirteçleri de çıktı sayıldığından sınır daha yüksektir.
    /// </summary>
    public TierOptions Strong { get; set; } = new()
    {
        Model = "bonsai-2:9b",
        Think = true,
        MaxOutputTokens = 2000,
        InputPer1K = 0.0030m,
        OutputPer1K = 0.0090m,
    };

    /// <summary>
    /// Modelin istekten sonra ekran kartı belleğinde kalma süresi (Ollama <c>keep_alive</c>). Sunucu ve 12 GB kart
    /// başka bir projeyle paylaşıldığı için kısa tutulur.
    /// </summary>
    public string KeepAlive { get; set; } = "2m";

    /// <summary>
    /// Bağlam penceresi (Ollama <c>num_ctx</c>). Ollama'nın varsayılanı sistem istemi + araç şemaları + araç
    /// sonuçları için küçüktür; taşan kısım sessizce kesilir ve model kuralları "unutur".
    /// </summary>
    public int ContextTokens { get; set; } = 8192;

    /// <summary>
    /// Araç döngüsünün üst sınırı: bir kullanıcı mesajı için model en fazla bu kadar tur araç çağırabilir. Sınıra
    /// gelinince model son bir kez, araçsız çağrılır ve elindekiyle cevap vermek zorunda kalır.
    /// </summary>
    public int MaxToolIterations { get; set; } = 6;

    /// <summary>Bir kullanıcı mesajında çalıştırılacak toplam araç çağrısı sınırı (tek turda birden çok çağrı olabilir).</summary>
    public int MaxToolCalls { get; set; } = 10;

    /// <summary>Modele geri okunan geçmiş: son kaç kullanıcı turu.</summary>
    public int HistoryTurns { get; set; } = 6;

    /// <summary><c>search_policies</c> aracının modele verdiği parça sayısı (bağlamı doldurmamak için aramanın TopK'sinden az).</summary>
    public int PolicyPassages { get; set; } = 4;

    /// <summary><c>search_trips</c> aracının modele verdiği en çok sefer sayısı.</summary>
    public int MaxTripsPerSearch { get; set; } = 15;

    public TierOptions For(ModelTier tier) => tier == ModelTier.Strong ? Strong : Fast;
}

/// <summary>Bir model katmanının ayarları.</summary>
public sealed class TierOptions
{
    public string Model { get; set; } = string.Empty;

    /// <summary>
    /// Düşünen (reasoning) modellerde düşünme adımı (Ollama <c>think</c>). Model düşünmeyi kapatmayı desteklemiyorsa
    /// açık olmalıdır: kapalıyken akıl yürütme cevap metnine karışır (ölçüm: mülakat notu).
    /// </summary>
    public bool Think { get; set; }

    /// <summary>Tek model çağrısında üretilecek en çok belirteç; düşünme açıksa düşünme belirteçleri de buna dahildir.</summary>
    public int MaxOutputTokens { get; set; } = 700;

    /// <summary>
    /// Yerel modeller ücretsizdir; maliyet, bulut modeline geçilse ne ödeneceğini kıyaslamak için sanal birim
    /// fiyatla hesaplanır (1000 belirteç başına).
    /// </summary>
    public decimal InputPer1K { get; set; }

    public decimal OutputPer1K { get; set; }

    public decimal EstimateCost(int promptTokens, int completionTokens) =>
        (promptTokens * InputPer1K / 1000m) + (completionTokens * OutputPer1K / 1000m);
}
