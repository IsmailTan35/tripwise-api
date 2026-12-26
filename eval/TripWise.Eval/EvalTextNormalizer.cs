using System.Globalization;
using System.Text.RegularExpressions;

namespace TripWise.Eval;

/// <summary>
/// The "shared normalization" and <c>must_include</c> matching rule from eval/README.md. It is applied to both the answer
/// and the expected phrase before they are compared.
/// </summary>
internal static partial class EvalTextNormalizer
{
    private static readonly CultureInfo Turkish = CultureInfo.GetCultureInfo("tr-TR");

    public static string Normalize(string text)
    {
        // 1. Lowercase using Turkish rules.
        var value = text.ToLower(Turkish);

        // 3. Dash, currency, apostrophe.
        value = value.Replace('–', '-').Replace('—', '-').Replace("₺", "tl", StringComparison.Ordinal).Replace('’', '\'');

        // 4. Thousands separator: "3.000" → "3000".
        value = ThousandSeparator().Replace(value, string.Empty);

        // 2. "yüzde 15", "% 15", "15%" → "%15".
        value = PercentWord().Replace(value, "%$1");
        value = PercentSuffix().Replace(value, "%$1");

        return Whitespace().Replace(value, " ").Trim();
    }

    /// <summary>
    /// Whether the phrase occurs in the answer as a substring. A phrase starting with a digit must not have another digit
    /// to its left: "0 TL" does not count as a match inside "30 TL".
    /// </summary>
    public static bool Contains(string answer, string phrase)
    {
        var haystack = Normalize(answer);
        var needle = Normalize(phrase);

        if (needle.Length == 0)
        {
            return true;
        }

        var startsWithDigit = char.IsDigit(needle[0]);
        var index = haystack.IndexOf(needle, StringComparison.Ordinal);

        while (index >= 0)
        {
            if (!startsWithDigit || index == 0 || !char.IsDigit(haystack[index - 1]))
            {
                return true;
            }

            index = haystack.IndexOf(needle, index + 1, StringComparison.Ordinal);
        }

        return false;
    }

    [GeneratedRegex(@"(?<=\d)\.(?=\d{3}(\D|$))")]
    private static partial Regex ThousandSeparator();

    [GeneratedRegex(@"(?:yüzde|%)\s*(\d+)")]
    private static partial Regex PercentWord();

    [GeneratedRegex(@"(\d+)\s*%(?!\d)")]
    private static partial Regex PercentSuffix();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}
