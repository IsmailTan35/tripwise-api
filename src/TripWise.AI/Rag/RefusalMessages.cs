using System.Buffers;
using System.Collections.Frozen;

namespace TripWise.AI.Rag;

/// <summary>
/// Benzerlik eşiği geçilemediğinde model hiç çağrılmaz; "bilmiyorum" cevabı buradaki sabit metindir. Cevap sorunun
/// dilinde olsun diye kaba bir dil tahmini yapılır. Varsayılan Türkçedir (kullanıcılar çoğunlukla Türkçe ve sıkça
/// Türkçe karakter kullanmadan yazar); yalnızca Türkçe harf yoksa ve sık geçen İngilizce kelimeler görülüyorsa İngilizce.
/// </summary>
internal static class RefusalMessages
{
    public const string Turkish =
        "Bu konuda elimdeki belgelerde bilgi yok, bu yüzden cevap veremiyorum. İlgili firmayla iletişime geçmenizi öneririm.";

    public const string English =
        "I don't have information about this in the documents available to me, so I can't answer. Please contact the bus company directly.";

    private static readonly FrozenSet<string> EnglishHints = new[]
    {
        "the", "is", "are", "do", "does", "can", "how", "what", "when", "where", "much", "many", "my", "you", "for", "with", "there", "which",
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    private static readonly SearchValues<char> TurkishLetters = SearchValues.Create("çğıöşüÇĞİÖŞÜ");

    public static string For(string question)
    {
        if (question.AsSpan().IndexOfAny(TurkishLetters) >= 0)
        {
            return Turkish;
        }

        var words = question.Split([' ', ',', '.', '?', '!', '\'', '\n'], StringSplitOptions.RemoveEmptyEntries);
        var looksEnglish = words.Count(EnglishHints.Contains) >= 2;

        return looksEnglish ? English : Turkish;
    }
}
