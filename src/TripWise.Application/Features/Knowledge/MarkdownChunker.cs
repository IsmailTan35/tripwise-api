using System.Text;

namespace TripWise.Application.Features.Knowledge;

/// <summary>
/// Bir bölümün metnini en fazla <c>chunkSize</c> karakterlik, örtüşen parçalara böler. Bölme önceliği:
/// paragraf, satır, cümle, kelime. Bölüm sınırını aşmamak çağıranın işidir: her <c>##</c> bölümü için ayrı çağrılır.
/// </summary>
/// <remarks>
/// Neden karakter, belirteç (token) değil: bge-m3 8192 belirteç alır, 1200 karakter bunun çok altındadır; karakter
/// saymak modelden bağımsızdır ve testi kolaydır. C# <c>string</c> UTF-16'dır; Türkçe harflerin hepsi tek
/// <c>char</c> olduğu için bir harf ortadan bölünmez.
/// </remarks>
public static class MarkdownChunker
{
    private enum Boundary
    {
        Word = 0,
        Sentence = 1,
        Line = 2,
        Paragraph = 3,
    }

    /// <summary>Metnin bölünemeyen en küçük birimi ve ardından gelen sınırın türü.</summary>
    private readonly record struct Unit(string Text, Boundary After);

    public static IReadOnlyList<string> Split(string text, int chunkSize, int overlap)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentOutOfRangeException.ThrowIfLessThan(chunkSize, 1);
        ArgumentOutOfRangeException.ThrowIfNegative(overlap);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(overlap, chunkSize);

        text = PolicyDocumentParser.NormalizeNewLines(text).Trim();

        if (text.Length == 0)
        {
            return [];
        }

        if (text.Length <= chunkSize)
        {
            return [text];
        }

        var units = BreakLongUnits(ToUnits(text), chunkSize);
        var chunks = new List<string>();
        var start = 0;
        var overlapUnits = 0;

        while (start < units.Count)
        {
            var end = Fill(units, start, chunkSize);

            // Örtüşmeyle başlayan parçaya yeni hiçbir birim sığmadıysa örtüşmeden vazgeçilir;
            // yoksa aynı metni tekrarlayan, ilerlemeyen bir parça üretilirdi.
            if (overlapUnits > 0 && end <= start + overlapUnits)
            {
                start += overlapUnits;
                overlapUnits = 0;
                continue;
            }

            if (end < units.Count)
            {
                end = PreferStrongBoundary(units, start + overlapUnits, end, chunkSize);
            }

            chunks.Add(Join(units, start, end));

            if (end >= units.Count)
            {
                break;
            }

            // Sonraki parça, bu parçanın sonundaki birimlerden "overlap" karaktere sığanlarla başlar.
            var next = end;
            var carried = 0;

            while (next > start + 1 && carried + units[next - 1].Text.Length <= overlap)
            {
                carried += units[next - 1].Text.Length;
                next--;
            }

            overlapUnits = end - next;
            start = next;
        }

        return chunks;
    }

    /// <summary>start'tan başlayarak chunkSize'a sığan son birimin bir sonrasını döner (en az bir birim alınır).</summary>
    private static int Fill(List<Unit> units, int start, int chunkSize)
    {
        var length = 0;
        var end = start;

        while (end < units.Count)
        {
            // Parçanın sonundaki boşluk kırpılacağı için son birimin kırpılmış uzunluğu sayılır.
            var candidate = length + units[end].Text.TrimEnd().Length;

            if (candidate > chunkSize && end > start)
            {
                break;
            }

            length += units[end].Text.Length;
            end++;
        }

        return end;
    }

    /// <summary>
    /// Parça doluysa kesim yeri olarak, parçanın ikinci yarısındaki en güçlü sınır (paragraf > satır > cümle) seçilir;
    /// böylece bir madde listesi ya da paragraf mümkün olduğunca bütün kalır.
    /// </summary>
    private static int PreferStrongBoundary(List<Unit> units, int firstNew, int end, int chunkSize)
    {
        var best = end;
        var bestBoundary = units[end - 1].After;
        var length = 0;

        for (var i = firstNew; i < end; i++)
        {
            length += units[i].Text.Length;

            if (length * 2 >= chunkSize && units[i].After > bestBoundary)
            {
                best = i + 1;
                bestBoundary = units[i].After;
            }
            else if (length * 2 >= chunkSize && units[i].After == bestBoundary)
            {
                best = i + 1;
            }
        }

        return best;
    }

    private static string Join(List<Unit> units, int start, int end)
    {
        var builder = new StringBuilder();

        for (var i = start; i < end; i++)
        {
            builder.Append(units[i].Text);
        }

        return builder.ToString().Trim();
    }

    /// <summary>Metni cümle/satır birimlerine ayırır; her birim, ardındaki boşluğu da taşır (birleştirince metin aynen çıkar).</summary>
    private static List<Unit> ToUnits(string text)
    {
        var units = new List<Unit>();
        var unitStart = 0;
        var i = 0;

        while (i < text.Length)
        {
            var c = text[i];
            var endsSentence = c is '.' or '!' or '?' or '…' or ':' or ';';

            if (c != '\n' && !(endsSentence && i + 1 < text.Length && char.IsWhiteSpace(text[i + 1])))
            {
                i++;
                continue;
            }

            // Sınır bulundu: noktalama (varsa) ve ardından gelen tüm boşluklar bu birime eklenir.
            var j = c == '\n' ? i : i + 1;
            var newLines = 0;

            while (j < text.Length && char.IsWhiteSpace(text[j]))
            {
                if (text[j] == '\n')
                {
                    newLines++;
                }

                j++;
            }

            var boundary = newLines >= 2 ? Boundary.Paragraph : newLines == 1 ? Boundary.Line : Boundary.Sentence;
            units.Add(new Unit(text[unitStart..j], boundary));
            unitStart = j;
            i = j;
        }

        if (unitStart < text.Length)
        {
            units.Add(new Unit(text[unitStart..], Boundary.Paragraph));
        }

        return units;
    }

    /// <summary>chunkSize'dan uzun tek bir cümle kelime sınırından, tek bir kelime bile sığmıyorsa karakterden bölünür.</summary>
    private static List<Unit> BreakLongUnits(List<Unit> units, int chunkSize)
    {
        if (units.TrueForAll(unit => unit.Text.Length <= chunkSize))
        {
            return units;
        }

        var result = new List<Unit>(units.Count);

        foreach (var unit in units)
        {
            if (unit.Text.Length <= chunkSize)
            {
                result.Add(unit);
                continue;
            }

            var pieceStart = 0;

            while (unit.Text.Length - pieceStart > chunkSize)
            {
                var cut = unit.Text.LastIndexOf(' ', pieceStart + chunkSize - 1, chunkSize);
                cut = cut <= pieceStart ? pieceStart + chunkSize : cut + 1;
                result.Add(new Unit(unit.Text[pieceStart..cut], Boundary.Word));
                pieceStart = cut;
            }

            result.Add(new Unit(unit.Text[pieceStart..], unit.After));
        }

        return result;
    }
}
