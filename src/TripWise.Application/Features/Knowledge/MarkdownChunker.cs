using System.Text;

namespace TripWise.Application.Features.Knowledge;

/// <summary>
/// Splits a section's text into overlapping chunks of at most <c>chunkSize</c> characters. Split priority:
/// paragraph, line, sentence, word. Not crossing the section boundary is the caller's job: it is called separately for each <c>##</c> section.
/// </summary>
/// <remarks>
/// Why characters and not tokens: bge-m3 accepts 8192 tokens and 1200 characters is far below that; counting
/// characters is model-independent and easy to test. A C# <c>string</c> is UTF-16; since every Turkish letter is a single
/// <c>char</c>, a letter is never split in the middle.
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

    /// <summary>The smallest indivisible unit of the text and the kind of boundary that follows it.</summary>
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

            // If no new unit fits into a chunk that starts with the overlap, the overlap is dropped;
            // otherwise a chunk that repeats the same text and makes no progress would be produced.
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

            // The next chunk starts with those units at the end of this chunk that fit into "overlap" characters.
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

    /// <summary>Starting from start, returns the index just past the last unit that fits into chunkSize (at least one unit is taken).</summary>
    private static int Fill(List<Unit> units, int start, int chunkSize)
    {
        var length = 0;
        var end = start;

        while (end < units.Count)
        {
            // Because the whitespace at the end of the chunk will be trimmed, the trimmed length of the last unit is counted.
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
    /// If the chunk is full, the strongest boundary (paragraph > line > sentence) in the second half of the chunk is chosen
    /// as the cut point; this keeps a bullet list or a paragraph whole as far as possible.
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

    /// <summary>Splits the text into sentence/line units; each unit also carries the whitespace after it (joining them reproduces the text exactly).</summary>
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

            // Boundary found: the punctuation (if any) and all the whitespace after it are added to this unit.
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

    /// <summary>A single sentence longer than chunkSize is split at word boundaries, or by character if not even a single word fits.</summary>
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
