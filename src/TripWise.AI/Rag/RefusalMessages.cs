using System.Buffers;
using System.Collections.Frozen;

namespace TripWise.AI.Rag;

/// <summary>
/// When the similarity threshold is not met the model is never called; the "I don't know" answer is the fixed text here. A rough
/// language guess is made so that the answer is in the question's language. The default is Turkish (users mostly write in Turkish, often
/// without Turkish characters); English only when there are no Turkish letters and common English words are seen.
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
