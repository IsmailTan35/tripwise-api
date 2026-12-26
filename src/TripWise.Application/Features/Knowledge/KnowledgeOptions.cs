namespace TripWise.Application.Features.Knowledge;

/// <summary>
/// "Knowledge" yapılandırma bölümü: RAG hattının ayarları. Varsayılanlar değerlendirme setiyle ölçülerek seçildi
/// (bkz. docs/interview/06-rag-hatti.md); ortam değişkeniyle değiştirilebilir (ör. <c>Knowledge__TopK=4</c>).
/// </summary>
public sealed class KnowledgeOptions
{
    public const string SectionName = "Knowledge";

    /// <summary>
    /// Politika belgelerinin klasörü. Göreli yol, uygulamanın çalıştığı klasörden yukarı doğru aranır
    /// (depo kökündeki <c>docs/policies</c> böyle bulunur); konteynerde mutlak yol verin.
    /// </summary>
    public string PoliciesPath { get; set; } = "docs/policies";

    /// <summary>Açıksa API başlarken belgeler arka planda içe aktarılır (değişmeyen belge yeniden gömülmez).</summary>
    public bool IngestOnStartup { get; set; }

    /// <summary>Bir parçanın en fazla karakter sayısı. Parça hiçbir zaman <c>##</c> bölüm sınırını aşmaz.</summary>
    public int ChunkSize { get; set; } = 1200;

    /// <summary>Aynı bölümden art arda gelen iki parçanın paylaştığı yaklaşık karakter sayısı.</summary>
    public int ChunkOverlap { get; set; } = 200;

    /// <summary>
    /// Açıksa gömülen metnin başına belge ve bölüm başlığı eklenir ("Poyraz Turizm Bagaj Politikası - El bagajı").
    /// Saklanan parça metni değişmez; yalnızca vektör, parçanın hangi firmaya ve konuya ait olduğunu da taşır.
    /// </summary>
    public bool EmbedHeadings { get; set; } = true;

    /// <summary>Aramanın döndürdüğü parça sayısı.</summary>
    public int TopK { get; set; } = 6;

    /// <summary>Hibrit aramada her sıralamadan (vektör, sözcük) birleştirmeye giren aday sayısı.</summary>
    public int CandidateCount { get; set; } = 30;

    /// <summary>Açıksa vektör sıralaması BM25 sözcük sıralamasıyla RRF kullanılarak birleştirilir.</summary>
    public bool HybridSearch { get; set; }

    /// <summary>RRF sabiti: <c>puan = Σ 1 / (k + sıra)</c>.</summary>
    public int RrfK { get; set; } = 60;

    /// <summary>
    /// "Bilmiyorum" eşiği: en iyi parçanın kosinüs benzerliği bunun altındaysa derlemde cevap yok sayılır,
    /// model hiç çağrılmaz.
    /// 0,40 ölçümle seçildi: cevaplanabilir 38 soruda en düşük benzerlik 0,458, yani bu değer hiçbir gerçek soruyu
    /// reddetmiyor; alan dışı soruları (0,34) model çağrılmadan kesiyor. Yakın ıskalar (0,54-0,63) eşikle ayrılamaz,
    /// onları modelin <c>answerable</c> kararı yakalar. Gömme modeli değişirse yeniden ölçülmelidir.
    /// </summary>
    public double MinSimilarity { get; set; } = 0.40;

    /// <summary>Cevap üretirken modele verilen parça sayısı (en fazla <see cref="TopK"/>).</summary>
    public int AnswerContextChunks { get; set; } = 6;
}
