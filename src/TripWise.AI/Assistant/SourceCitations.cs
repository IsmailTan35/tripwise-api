using System.Globalization;
using System.Text.RegularExpressions;
using TripWise.AI.Assistant.Text;
using TripWise.Application.Features.Knowledge;

namespace TripWise.AI.Assistant;

/// <summary>
/// Converts the "[1][3]" citations in the model's answer into a source list and strips the markers from the text. Sources
/// are returned in the structured field (<c>sources</c>); the UI shows them below the answer by section name.
/// </summary>
internal static partial class SourceCitations
{
    /// <summary>Number of top chunks counted as sources when the model answered without writing citations (same rule as in the RAG pipeline).</summary>
    public const int FallbackSourceCount = 2;

    /// <param name="passages">Chunks given to the model in this turn; index in the list + 1 is the chunk's number.</param>
    /// <param name="fallback">Chunks counted as sources if the model wrote no citation; if not given, the first two chunks.</param>
    public static (string Answer, IReadOnlyList<KnowledgeSource> Sources) Extract(
        string answer,
        IReadOnlyList<PolicyChunkHit> passages,
        IReadOnlyList<PolicyChunkHit>? fallback = null)
    {
        ArgumentNullException.ThrowIfNull(answer);
        ArgumentNullException.ThrowIfNull(passages);

        // If no policy search was made, bracketed numbers are not citations; the text is left untouched.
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

        // With no citation the top chunks count as sources: the answer was generated from those chunks, and showing an answer
        // without sources is worse than showing extra sources.
        // Exception: if the answer says "belgelerde bu bilgi yok" there is no source to show either (seen in a live trial:
        // under a student discount question not covered by the corpus, two unrelated sections showed up as sources).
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

    // Works on folded (lowercase, diacritic-free) text. A rough heuristic; if it misses, the result is extra sources.
    [GeneratedRegex(@"bilgi\w*\s+(bulunma|yok|yer alm|mevcut degil)|bulunamadi|yer almiyor|belirtilmemis|bilgim yok")]
    private static partial Regex DeniesKnowledge();

    [GeneratedRegex(@"\d+")]
    private static partial Regex Number();

    [GeneratedRegex(@"[ \t]+([.,;:!?])")]
    private static partial Regex SpaceBeforePunctuation();
}
