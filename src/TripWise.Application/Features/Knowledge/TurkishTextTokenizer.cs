using System.Collections.Frozen;
using System.Globalization;
using System.Text;

namespace TripWise.Application.Features.Knowledge;

/// <summary>
/// Sözcük eşleşmesi (BM25) için Türkçe metni terimlere çevirir. Amaç dilbilgisi değil, "bagajım", "bagaja",
/// "Bagaj" ve yazım hatalı "açıga" gibi biçimlerin aynı terime düşmesidir.
/// </summary>
public static class TurkishTextTokenizer
{
    /// <summary>
    /// Kökü yaklaşık bulmak için terimin ilk kaç harfi tutulur (Türkçe sondan eklemeli: ekler sonda). 4 harf,
    /// ünsüz yumuşamasını da karşılar: "köpek" ile "köpeği", "çocuk" ile "çocuğum" aynı terime ("kope", "cocu") düşer.
    /// </summary>
    public const int StemLength = 4;

    private static readonly CultureInfo Turkish = CultureInfo.GetCultureInfo("tr-TR");

    // Neredeyse her parçada geçen, ayırt edici olmayan kelimeler (aksanları kaldırılmış biçimleriyle).
    // RagLLM dersi: bunlar atılmazsa her parçayla eşleşip sözcük sıralamasını bozuyor.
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

        // tr-TR kuralıyla küçük harf: "I" → "ı", "İ" → "i". (Kültürsüz ToLower "I"yı "i" yapar.)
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

            // Kesme işaretinden sonraki ek atılır: "Poyraz'da" → "poyraz", "kg'ı" → "kg".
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

            // Sayılar ("12", "30") olduğu gibi kalır; tek harfli kelimeler atılır.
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

    /// <summary>Türkçe'ye özgü harfleri ASCII karşılığına indirir; "açığa" ile "aciga" aynı terim olur.</summary>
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
