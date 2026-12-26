using System.Buffers;
using System.Collections.Frozen;

namespace TripWise.AI.Rag;

/// <summary>
/// Benzerlik eşiği geçilemediğinde model hiç çağrılmaz; "bilmiyorum" cevabı buradaki sabit metindir. Cevap sorunun
/// dilinde olsun diye kaba bir dil tahmini yapılır: Türkçe'ye özgü harf ya da sık geçen Türkçe kelime varsa Türkçe.
/// </summary>
internal static class RefusalMessages
{
    public const string Turkish =
        "Bu konuda elimdeki belgelerde bilgi yok, bu yüzden cevap veremiyorum. İlgili firmayla iletişime geçmenizi öneririm.";

    public const string English =
        "I don't have information about this in the documents available to me, so I can't answer. Please contact the bus company directly.";

    private static readonly FrozenSet<string> TurkishHints = new[]
    {
        "mi", "mu", "ne", "nasil", "nasıl", "kac", "kaç", "var", "bilet", "bagaj", "iade", "iptal", "icin", "için", "ve", "bir",
        "otobus", "otobüs", "sefer", "koltuk", "ucret", "ücret", "firma", "kadar", "olur", "nedir",
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    private static readonly SearchValues<char> TurkishLetters = SearchValues.Create("çğıöşüÇĞİÖŞÜ");

    public static string For(string question)
    {
        if (question.AsSpan().IndexOfAny(TurkishLetters) >= 0)
        {
            return Turkish;
        }

        var words = question.Split([' ', ',', '.', '?', '!', '\'', '\n'], StringSplitOptions.RemoveEmptyEntries);
        var looksEnglish = words.Length > 0 && !words.Any(TurkishHints.Contains);

        return looksEnglish ? English : Turkish;
    }
}
