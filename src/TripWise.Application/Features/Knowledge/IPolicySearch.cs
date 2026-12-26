using TripWise.Application.Common.Results;

namespace TripWise.Application.Features.Knowledge;

/// <summary>
/// Politika belgelerinde anlamsal arama. HTTP'den bağımsızdır: hem <c>/api/knowledge</c> uç noktaları hem de
/// asistanın <c>search_policies</c> aracı bunu çağırır. Uygulaması Infrastructure'dadır (SQL Server vektör araması).
/// </summary>
public interface IPolicySearch
{
    /// <summary>
    /// Soruya en yakın parçaları döner. Başarısızlıklar: bilinmeyen firma (400), model sunucusu kapalı (503).
    /// </summary>
    Task<Result<PolicySearchResult>> SearchAsync(PolicySearchQuery query, CancellationToken cancellationToken);
}

/// <param name="Question">Kullanıcının sorusu (olduğu gibi; yazım hatası düzeltilmez).</param>
/// <param name="Company">
/// Firma slug'ı (<c>poyraz</c>, <c>ege-yildizi</c>, <c>bozkir</c>). Verilirse yalnızca o firmanın ve platformun
/// (<c>tripwise</c>) belgelerinde aranır; boşsa tüm belgelerde.
/// </param>
/// <param name="TopK">Dönecek parça sayısı; boşsa <see cref="KnowledgeOptions.TopK"/>.</param>
public sealed record PolicySearchQuery(string Question, string? Company = null, int? TopK = null);

/// <param name="Hits">En iyiden kötüye sıralı parçalar.</param>
/// <param name="BestSimilarity">Süzgeçten geçen parçalar içindeki en yüksek kosinüs benzerliği; derlem boşsa null.</param>
/// <param name="IsAnswerable">
/// <see cref="BestSimilarity"/> eşiği (<see cref="KnowledgeOptions.MinSimilarity"/>) geçiyor mu. <c>false</c> ise
/// derlemde bu soruya cevap olmadığı varsayılmalı ve parçalardan cevap üretilmemelidir.
/// </param>
/// <param name="EmbeddingMs">Sorunun gömülmesi için geçen süre.</param>
/// <param name="SearchMs">Veritabanı araması (ve varsa birleştirme) için geçen süre.</param>
public sealed record PolicySearchResult(
    IReadOnlyList<PolicyChunkHit> Hits,
    double? BestSimilarity,
    bool IsAnswerable,
    long EmbeddingMs,
    long SearchMs);

/// <summary>Bulunan bir parça ve kaynağı. Kaynak gösterimi <see cref="FileName"/> + <see cref="Section"/> ile yapılır.</summary>
/// <param name="Content">Parçanın metni.</param>
/// <param name="FileName">Belgenin dosya adı (ör. <c>poyraz-bagaj.md</c>).</param>
/// <param name="DocumentTitle">Belgenin YAML <c>title</c> alanı.</param>
/// <param name="Section">Parçanın ait olduğu <c>##</c> bölüm başlığı.</param>
/// <param name="Company">Belgenin firması; platform belgelerinde <c>tripwise</c>.</param>
/// <param name="Category">Belge türü (<c>refund</c>, <c>baggage</c>, <c>faq</c>, <c>booking</c>).</param>
/// <param name="Similarity">Soru ile parça arasındaki kosinüs benzerliği (1 = aynı).</param>
/// <param name="Score">Sıralamada kullanılan puan: yalnızca vektör aramasında benzerlik, hibritte RRF puanı.</param>
public sealed record PolicyChunkHit(
    string Content,
    string FileName,
    string DocumentTitle,
    string Section,
    string Company,
    string? Category,
    double Similarity,
    double Score);
