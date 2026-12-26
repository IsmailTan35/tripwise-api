using System.Globalization;
using System.Text;

namespace TripWise.AI.Assistant.Text;

internal static class TurkishText
{
    private static readonly CultureInfo Turkish = CultureInfo.GetCultureInfo("tr-TR");

    /// <summary>
    /// Kalıp eşleştirme için metni sadeleştirir: Türkçe kurallarıyla küçük harf, aksanlar kaldırılır
    /// ("Öbür gün AKŞAM" → "obur gun aksam"), ardışık boşluklar teke iner. Kullanıcılar sıkça Türkçe karakter
    /// kullanmadan yazdığı için iki yazım da aynı kalıba düşmelidir.
    /// </summary>
    public static string Fold(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        // tr-TR ile küçültme: "I" → "ı", "İ" → "i". Kültürsüz ToLower "I"yı "i" yapar ve "ISPARTA" yanlış katlanır.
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
