using System.Globalization;
using System.Text;

namespace TripWise.AI.Assistant.Text;

internal static class TurkishText
{
    private static readonly CultureInfo Turkish = CultureInfo.GetCultureInfo("tr-TR");

    /// <summary>
    /// Simplifies text for pattern matching: lowercased with Turkish rules, diacritics removed
    /// ("Öbür gün AKŞAM" → "obur gun aksam"), consecutive whitespace collapsed to one. Since users often write without
    /// Turkish characters, both spellings must fall into the same pattern.
    /// </summary>
    public static string Fold(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        // Lowercasing with tr-TR: "I" → "ı", "İ" → "i". A culture-less ToLower turns "I" into "i" and "ISPARTA" folds wrongly.
        var lower = text.ToLower(Turkish);
        var builder = new StringBuilder(lower.Length);
        var previousWasSpace = false;

        foreach (var c in lower)
        {
            var folded = c switch
            {
                'ç' => 'c',
                'ğ' => 'g',
                'ı' => 'i',
                'ö' => 'o',
                'ş' => 's',
                'ü' => 'u',
                'â' => 'a',
                'î' => 'i',
                'û' => 'u',
                '’' or '`' => '\'',
                _ => c,
            };

            if (char.IsWhiteSpace(folded))
            {
                if (!previousWasSpace && builder.Length > 0)
                {
                    builder.Append(' ');
                }

                previousWasSpace = true;
                continue;
            }

            builder.Append(folded);
            previousWasSpace = false;
        }

        return builder.ToString().TrimEnd();
    }
}
