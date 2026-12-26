using Microsoft.EntityFrameworkCore;
using TripWise.AI.Assistant.Text;
using TripWise.Application.Common.Persistence;

namespace TripWise.AI.Assistant.Tools;

/// <summary>
/// Modelin yazdığı şehir ve firma adlarını katalogdaki kayıtlara çözer. Model "Bozkır Ekspres" ya da "bozkir"
/// yazabilir, "Ankra" gibi bir yazım hatasını aynen aktarabilir; bilinmeyen değerde boş sonuç dönmek yerine
/// geçerli değerlerin listesiyle hata dönülür, böylece model kendini düzeltebilir.
/// </summary>
internal sealed class CatalogLookup(IApplicationDbContext db)
{
    private List<string>? _cities;
    private List<(string Slug, string Name)>? _companies;

    /// <summary>Durağı olan şehirler, katalogdaki yazımıyla.</summary>
    public async Task<IReadOnlyList<string>> GetCitiesAsync(CancellationToken cancellationToken) =>
        _cities ??= await db.Stations.AsNoTracking().Select(s => s.City).Distinct().OrderBy(c => c).ToListAsync(cancellationToken);

    /// <summary>Şehrin katalogdaki yazımı ("izmir" → "İzmir"); bilinmiyorsa null.</summary>
    public async Task<string?> ResolveCityAsync(string city, CancellationToken cancellationToken)
    {
        var wanted = TurkishText.Fold(city);
        return (await GetCitiesAsync(cancellationToken)).FirstOrDefault(known => TurkishText.Fold(known) == wanted);
    }

    public async Task<IReadOnlyList<(string Slug, string Name)>> GetCompaniesAsync(CancellationToken cancellationToken)
    {
        if (_companies is null)
        {
            var rows = await db.Companies.AsNoTracking()
                .Where(c => c.IsActive)
                .OrderBy(c => c.Slug)
                .Select(c => new { c.Slug, c.Name })
                .ToListAsync(cancellationToken);

            _companies = [.. rows.Select(c => (c.Slug, c.Name))];
        }

        return _companies;
    }

    /// <summary>
    /// Firma slug'ı. Slug ("ege-yildizi"), tam ad ("Ege Yıldızı") ya da adın ilk kelimesi ("Poyraz", "Bozkır")
    /// kabul edilir; bilinmiyorsa null.
    /// </summary>
    public async Task<string?> ResolveCompanyAsync(string company, CancellationToken cancellationToken)
    {
        var wanted = Key(company);

        foreach (var (slug, name) in await GetCompaniesAsync(cancellationToken))
        {
            var nameKey = Key(name);
            var firstWord = Key(name.Split(' ')[0]);

            if (wanted == Key(slug) || wanted == nameKey || wanted == firstWord || (wanted.Length >= 4 && nameKey.StartsWith(wanted, StringComparison.Ordinal)))
            {
                return slug;
            }
        }

        return null;
    }

    public async Task<string> DescribeCompaniesAsync(CancellationToken cancellationToken) =>
        string.Join(", ", (await GetCompaniesAsync(cancellationToken)).Select(c => $"{c.Slug} ({c.Name})"));

    // Karşılaştırma anahtarı: aksansız, küçük harf, boşluk ve tire yok ("Ege Yıldızı" = "ege-yildizi" = "egeyildizi").
    private static string Key(string text) =>
        TurkishText.Fold(text).Replace(" ", string.Empty, StringComparison.Ordinal).Replace("-", string.Empty, StringComparison.Ordinal);
}
