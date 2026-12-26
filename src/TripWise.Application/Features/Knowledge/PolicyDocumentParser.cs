using System.Globalization;
using System.Text;
using TripWise.Application.Common.Results;

namespace TripWise.Application.Features.Knowledge;

/// <summary>
/// <c>docs/policies/*.md</c> biçimini ayrıştırır: en başta <c>---</c> satırları arasında düz "anahtar: değer"
/// ön bilgisi, ardından <c>## Başlık</c> ile ayrılan bölümler. Ön bilgi yalnızca beş düz alan içerdiği için tam bir
/// YAML kitaplığı yerine küçük bir ayrıştırıcı yeterli (iç içe yapı, liste, çok satırlı değer desteklenmez).
/// </summary>
public static class PolicyDocumentParser
{
    /// <summary>Platformun kendi belgelerinin firma değeri; bu belgeler her firma süzgecinde de görünür.</summary>
    public const string PlatformCompany = "tripwise";

    private const string FrontMatterFence = "---";
    private const string SectionPrefix = "## ";

    public static Result<PolicyDocument> Parse(string fileName, string text)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        ArgumentNullException.ThrowIfNull(text);

        // Windows satır sonları (CRLF) ve dosya başındaki BOM tek biçime indirilir; özet ve parça sınırları
        // dosyanın hangi işletim sisteminde kaydedildiğine bağlı kalmaz.
        var lines = NormalizeNewLines(text).Split('\n');

        if (lines.Length == 0 || lines[0].Trim() != FrontMatterFence)
        {
            return KnowledgeErrors.InvalidDocument(fileName, "Belge '---' ile başlayan bir ön bilgi bloğu içermiyor.");
        }

        var closing = Array.FindIndex(lines, 1, line => line.Trim() == FrontMatterFence);

        if (closing < 0)
        {
            return KnowledgeErrors.InvalidDocument(fileName, "Ön bilgi bloğu kapatılmamış ('---' eksik).");
        }

        var meta = ParseFrontMatter(lines.AsSpan(1, closing - 1));

        if (!meta.TryGetValue("title", out var title) || string.IsNullOrWhiteSpace(title))
        {
            return KnowledgeErrors.InvalidDocument(fileName, "Ön bilgide 'title' alanı yok.");
        }

        if (!meta.TryGetValue("company", out var company) || string.IsNullOrWhiteSpace(company))
        {
            return KnowledgeErrors.InvalidDocument(fileName, "Ön bilgide 'company' alanı yok.");
        }

        DateOnly? effectiveDate = null;

        if (meta.TryGetValue("effective_date", out var rawDate) && !string.IsNullOrWhiteSpace(rawDate))
        {
            if (!DateOnly.TryParseExact(rawDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
            {
                return KnowledgeErrors.InvalidDocument(fileName, $"'effective_date' yyyy-MM-dd biçiminde değil: {rawDate}");
            }

            effectiveDate = parsed;
        }

        var sections = ParseSections(lines.AsSpan(closing + 1), title);

        if (sections.Count == 0)
        {
            return KnowledgeErrors.InvalidDocument(fileName, "Belgede içerik yok.");
        }

        return new PolicyDocument(
            fileName,
            title,
            company.ToLowerInvariant(),
            meta.GetValueOrDefault("category"),
            meta.GetValueOrDefault("version"),
            effectiveDate,
            sections);
    }

    public static string NormalizeNewLines(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return text.TrimStart('\uFEFF').Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
    }

    private static Dictionary<string, string> ParseFrontMatter(ReadOnlySpan<string> lines)
    {
        var meta = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var raw in lines)
        {
            var line = raw.Trim();

            if (line.Length == 0 || line[0] == '#')
            {
                continue;
            }

            // Yalnızca ilk ':' ayırıcıdır; değerin içinde ':' olabilir (ör. bir saat).
            var colon = line.IndexOf(':', StringComparison.Ordinal);

            if (colon <= 0)
            {
                continue;
            }

            meta[line[..colon].Trim()] = Unquote(line[(colon + 1)..].Trim());
        }

        return meta;
    }

    private static string Unquote(string value) =>
        value.Length >= 2 && ((value[0] == '"' && value[^1] == '"') || (value[0] == '\'' && value[^1] == '\''))
            ? value[1..^1]
            : value;

    private static List<PolicySection> ParseSections(ReadOnlySpan<string> lines, string documentTitle)
    {
        var sections = new List<PolicySection>();

        // İlk "##" başlığından önceki metin (varsa) belge başlığı adıyla ayrı bir bölüm olur.
        var heading = documentTitle;
        var body = new StringBuilder();

        foreach (var line in lines)
        {
            if (line.StartsWith(SectionPrefix, StringComparison.Ordinal))
            {
                Flush();
                heading = line[SectionPrefix.Length..].Trim();
                continue;
            }

            body.Append(line).Append('\n');
        }

        Flush();
        return sections;

        // Yerel fonksiyon: dıştaki değişkenleri (heading, body, sections) doğrudan kullanır.
        void Flush()
        {
            var content = body.ToString().Trim();
            body.Clear();

            if (content.Length > 0)
            {
                sections.Add(new PolicySection(heading, content));
            }
        }
    }
}
