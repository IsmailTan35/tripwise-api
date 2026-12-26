using System.Globalization;
using System.Text.RegularExpressions;

namespace TripWise.Eval;

/// <summary>
/// eval/README.md'deki "ortak normalleştirme" ve <c>must_include</c> eşleştirme kuralı. Cevap ile beklenen ifade
/// karşılaştırılmadan önce ikisine de uygulanır.
/// </summary>
internal static partial class EvalTextNormalizer
{
    private static readonly CultureInfo Turkish = CultureInfo.GetCultureInfo("tr-TR");

    public static string Normalize(string text)
    {
        // 1. Türkçe kurallarıyla küçük harf.
        var value = text.ToLower(Turkish);

        // 3. Tire, para birimi, kesme işareti.
        value = value.Replace('–', '-').Replace('—', '-').Replace("₺", "tl", StringComparison.Ordinal).Replace('’', '\'');

        // 4. Binlik ayırıcı: "3.000" → "3000".
        value = ThousandSeparator().Replace(value, string.Empty);

        // 2. "yüzde 15", "% 15", "15%" → "%15".
        value = PercentWord().Replace(value, "%$1");
        value = PercentSuffix().Replace(value, "%$1");

        return Whitespace().Replace(value, " ").Trim();
    }

    /// <summary>
    /// İfade cevapta alt dize olarak geçiyor mu. Rakamla başlayan ifadenin solunda başka rakam olmamalıdır:
    /// "0 TL", "30 TL" içinde eşleşmiş sayılmaz.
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
