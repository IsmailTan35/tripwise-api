using System.Collections.Frozen;
using System.Globalization;
using System.Text;

namespace TripWise.Application.Features.Knowledge;

/// <summary>
/// Turns Turkish text into terms for lexical matching (BM25). The goal is not grammar but that forms such as "bagajım",
/// "bagaja", "Bagaj" and the misspelled "açıga" fall onto the same term.
/// </summary>
public static class TurkishTextTokenizer
{
    /// <summary>
    /// How many leading letters of a term are kept to approximate the stem (Turkish is agglutinative: suffixes come last). 4 letters
    /// also covers consonant softening: "köpek" and "köpeği", "çocuk" and "çocuğum" fall onto the same term ("kope", "cocu").
    /// </summary>
    public const int StemLength = 4;

    private static readonly CultureInfo Turkish = CultureInfo.GetCultureInfo("tr-TR");

    // Non-discriminating words that occur in almost every chunk (in their diacritic-stripped forms).
    // Lesson from RagLLM: if these are not dropped they match every chunk and distort the lexical ranking.
    private static readonly FrozenSet<string> StopWords = new[]
    {
        "ve", "veya", "ya", "ile", "bir", "bu", "su", "o", "de", "da", "ki", "mi", "mu", "ne", "icin", "gibi", "ama",
        "en", "daha", "cok", "kadar", "var", "yok", "ise", "her", "hem", "nasil", "kac", "kaca", "olan", "olarak",
        "ben", "sen", "biz", "siz", "benim", "bana", "beni", "hangi", "nedir", "olur", "oluyor", "olsa", "midir",
        "miyim", "muyum", "misin", "musun", "mudur", "sey", "icin", "diye", "bile", "sonra", "once", "zaman",
        "ediyor", "eder", "etsem", "edersem", "yapar", "lazim", "gerek", "gerekir", "peki", "acaba", "falan",
    }.ToFrozenSet(StringComparer.Ordinal);

    public static IReadOnlyList<string> Tokenize(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        // Lowercase with the tr-TR rule: "I" → "ı", "İ" → "i". (A culture-less ToLower turns "I" into "i".)
        var lowered = text.ToLower(Turkish);
        var tokens = new List<string>();
        var current = new StringBuilder();
        var skipSuffix = false;

        foreach (var c in lowered)
        {
            if (char.IsLetterOrDigit(c))
            {
                if (!skipSuffix)
                {
                    current.Append(Fold(c));
                }

                continue;
            }

            // The suffix after an apostrophe is dropped: "Poyraz'da" → "poyraz", "kg'ı" → "kg".
            if (c is '\'' or '’' && current.Length > 0 && !skipSuffix)
            {
                skipSuffix = true;
                continue;
            }

            Flush();
        }

        Flush();
        return tokens;

        void Flush()
        {
            skipSuffix = false;

            if (current.Length == 0)
            {
                return;
            }

            var token = current.ToString();
            current.Clear();

            if (StopWords.Contains(token))
            {
                return;
            }

            // Numbers ("12", "30") stay as they are; single-letter words are dropped.
            if (char.IsDigit(token[0]))
            {
                tokens.Add(token);
            }
            else if (token.Length > 1)
            {
                tokens.Add(token.Length > StemLength ? token[..StemLength] : token);
            }
        }
    }

    /// <summary>Folds Turkish-specific letters to their ASCII counterparts; "açığa" and "aciga" become the same term.</summary>
    private static char Fold(char c) => c switch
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
        _ => c,
    };
}
