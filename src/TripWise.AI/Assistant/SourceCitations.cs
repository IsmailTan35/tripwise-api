using System.Globalization;
using System.Text.RegularExpressions;
using TripWise.AI.Assistant.Text;
using TripWise.Application.Features.Knowledge;

namespace TripWise.AI.Assistant;

/// <summary>
/// Modelin cevabındaki "[1][3]" atıflarını kaynak listesine çevirir ve işaretleri metinden ayıklar. Kaynaklar
/// yapısal alanda (<c>sources</c>) döner; arayüz onları cevabın altında bölüm adıyla gösterir.
/// </summary>
internal static partial class SourceCitations
{
    /// <summary>Model atıf yazmadan cevapladıysa kaynak sayılacak en iyi parça sayısı (RAG hattındaki kuralla aynı).</summary>
    public const int FallbackSourceCount = 2;

    /// <param name="passages">Bu turda modele verilen parçalar; dizideki sıra + 1 parçanın numarasıdır.</param>
    /// <param name="fallback">Model atıf yazmadıysa kaynak sayılacak parçalar; verilmezse ilk iki parça.</param>
    public static (string Answer, IReadOnlyList<KnowledgeSource> Sources) Extract(
        string answer,
        IReadOnlyList<PolicyChunkHit> passages,
        IReadOnlyList<PolicyChunkHit>? fallback = null)
    {
        ArgumentNullException.ThrowIfNull(answer);
        ArgumentNullException.ThrowIfNull(passages);

        // Politika aranmadıysa köşeli parantezli sayılar atıf değildir; metne dokunulmaz.
        if (passages.Count == 0)
        {
            return (answer, []);
        }

        var cited = Marker().Matches(answer)
            .SelectMany(match => Number().Matches(match.Value))
            .Select(match => int.Parse(match.Value, CultureInfo.InvariantCulture))
            .Where(number => number >= 1 && number <= passages.Count)
            .Distinct()
            .Select(number => passages[number - 1])
            .ToList();

        // Atıf yoksa en iyi parçalar kaynak sayılır: cevap o parçalardan üretildi ve kaynaksız cevap göstermek,
        // fazladan kaynak göstermekten daha kötü.
        // İstisna: cevap "belgelerde bu bilgi yok" diyorsa gösterilecek kaynak da yoktur (canlı denemede görüldü:
        // derlemde olmayan öğrenci indirimi sorusunun altında ilgisiz iki bölüm kaynak diye çıkıyordu).
        if (cited.Count == 0 && !DeniesKnowledge().IsMatch(TurkishText.Fold(answer)))
        {
            cited = [.. fallback ?? passages.Take(FallbackSourceCount)];
        }

        var sources = cited
            .Select(hit => new KnowledgeSource(hit.FileName, hit.DocumentTitle, hit.Section, hit.Company))
            .Distinct()
            .ToList();

        var cleaned = Marker().Replace(answer, string.Empty);
        cleaned = SpaceBeforePunctuation().Replace(cleaned, "$1");

        return (cleaned.Trim(), sources);
    }

    [GeneratedRegex(@"[ \t]*\[\d+(?:\s*,\s*\d+)*\]")]
    private static partial Regex Marker();

    // Katlanmış (küçük harf, aksansız) metin üzerinde çalışır. Kaba bir sezgiseldir; kaçırırsa sonuç fazladan kaynaktır.
    [GeneratedRegex(@"bilgi\w*\s+(bulunma|yok|yer alm|mevcut degil)|bulunamadi|yer almiyor|belirtilmemis|bilgim yok")]
    private static partial Regex DeniesKnowledge();

    [GeneratedRegex(@"\d+")]
    private static partial Regex Number();

    [GeneratedRegex(@"[ \t]+([.,;:!?])")]
    private static partial Regex SpaceBeforePunctuation();
}
