using Microsoft.EntityFrameworkCore;
using TripWise.AI.Assistant.Text;
using TripWise.Application.Common.Persistence;

namespace TripWise.AI.Assistant.Tools;

/// <summary>
/// Resolves the city and company names written by the model to catalog records. The model may write "Bozkır Ekspres" or
/// "bozkir", or pass along a typo such as "Ankra" as is; for an unknown value, instead of returning an empty result
/// an error with the list of valid values is returned, so the model can correct itself.
/// </summary>
internal sealed class CatalogLookup(IApplicationDbContext db)
{
    private List<string>? _cities;
    private List<(string Slug, string Name)>? _companies;

    /// <summary>Cities that have a station, in their catalog spelling.</summary>
    public async Task<IReadOnlyList<string>> GetCitiesAsync(CancellationToken cancellationToken) =>
        _cities ??= await db.Stations.AsNoTracking().Select(s => s.City).Distinct().OrderBy(c => c).ToListAsync(cancellationToken);

    /// <summary>The city's catalog spelling ("izmir" → "İzmir"); null if unknown.</summary>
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
    /// The company slug. The slug ("ege-yildizi"), the full name ("Ege Yıldızı") or the first word of the name ("Poyraz", "Bozkır")
    /// is accepted; null if unknown.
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

    // Comparison key: diacritic-free, lowercase, no spaces or dashes ("Ege Yıldızı" = "ege-yildizi" = "egeyildizi").
    private static string Key(string text) =>
        TurkishText.Fold(text).Replace(" ", string.Empty, StringComparison.Ordinal).Replace("-", string.Empty, StringComparison.Ordinal);
}
