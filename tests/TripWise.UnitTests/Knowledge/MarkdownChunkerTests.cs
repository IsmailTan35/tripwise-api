using TripWise.Application.Features.Knowledge;

namespace TripWise.UnitTests.Knowledge;

public sealed class MarkdownChunkerTests
{
    [Fact]
    public void Text_that_fits_is_returned_as_a_single_trimmed_chunk()
    {
        var chunks = MarkdownChunker.Split("  Kısa bir bölüm.\n\n", chunkSize: 1200, overlap: 200);

        Assert.Equal(["Kısa bir bölüm."], chunks);
    }

    [Fact]
    public void Empty_text_gives_no_chunks()
    {
        Assert.Empty(MarkdownChunker.Split(" \n ", 100, 10));
    }

    [Fact]
    public void Long_text_is_split_into_chunks_no_longer_than_the_limit()
    {
        var text = string.Join(" ", Enumerable.Range(1, 80).Select(i => $"Bu {i}. cümledir ve yeterince uzundur."));

        var chunks = MarkdownChunker.Split(text, chunkSize: 300, overlap: 60);

        Assert.True(chunks.Count > 5);
        Assert.All(chunks, chunk => Assert.InRange(chunk.Length, 1, 300));
    }

    [Fact]
    public void Consecutive_chunks_share_whole_sentences_up_to_the_overlap()
    {
        var sentences = Enumerable.Range(1, 40).Select(i => $"Cümle numarası {i:00} burada biter.").ToList();

        var chunks = MarkdownChunker.Split(string.Join(" ", sentences), chunkSize: 200, overlap: 70);

        for (var i = 1; i < chunks.Count; i++)
        {
            // The first sentence of the next chunk also appears in the previous chunk (the overlap is on a sentence boundary).
            var firstSentence = chunks[i][..(chunks[i].IndexOf('.', StringComparison.Ordinal) + 1)];

            Assert.Contains(firstSentence, chunks[i - 1], StringComparison.Ordinal);
            Assert.EndsWith(".", chunks[i - 1], StringComparison.Ordinal);
        }

        // The overlap is bounded: every sentence appears in at most two chunks and no sentence is lost.
        Assert.All(sentences, sentence => Assert.InRange(chunks.Count(chunk => chunk.Contains(sentence, StringComparison.Ordinal)), 1, 2));
    }

    [Fact]
    public void No_overlap_means_every_sentence_appears_exactly_once()
    {
        var sentences = Enumerable.Range(1, 30).Select(i => $"Cümle {i:00} biter.").ToList();

        var chunks = MarkdownChunker.Split(string.Join(" ", sentences), chunkSize: 100, overlap: 0);

        Assert.Equal(string.Join(" ", sentences), string.Join(" ", chunks));
    }

    [Fact]
    public void Paragraph_boundary_is_preferred_over_a_sentence_boundary()
    {
        var first = string.Join(" ", Enumerable.Repeat("Birinci paragrafın cümlesi.", 5));
        var second = string.Join(" ", Enumerable.Repeat("İkinci paragrafın cümlesi.", 5));

        // Limit 200: the first paragraph (139 characters) fits, and two more sentences from the second would fit; it is still cut at the paragraph end.
        var chunks = MarkdownChunker.Split($"{first}\n\n{second}", chunkSize: 200, overlap: 0);

        Assert.Equal(first, chunks[0]);
        Assert.StartsWith("İkinci paragrafın", chunks[1], StringComparison.Ordinal);
    }

    [Fact]
    public void List_items_are_kept_whole_when_splitting_by_line()
    {
        var items = Enumerable.Range(1, 12).Select(i => $"- Kalkışa {i} saat kala yapılan iptalde %{i * 5} kesinti uygulanır").ToList();

        var chunks = MarkdownChunker.Split(string.Join("\n", items), chunkSize: 180, overlap: 0);

        Assert.All(chunks, chunk => Assert.All(chunk.Split('\n'), line => Assert.Contains(line, items)));
        Assert.Equal(items, chunks.SelectMany(chunk => chunk.Split('\n')));
    }

    [Fact]
    public void Turkish_characters_survive_splitting_unchanged()
    {
        var sentence = "Çığ düştüğünde İstanbul'dan Iğdır'a giden şoför öğle yemeğini üşüyerek yedi.";
        var text = string.Join(" ", Enumerable.Repeat(sentence, 20));

        var chunks = MarkdownChunker.Split(text, chunkSize: 250, overlap: 80);

        Assert.True(chunks.Count > 1);
        Assert.All(chunks, chunk =>
        {
            Assert.Contains(chunk, text, StringComparison.Ordinal);
            Assert.StartsWith("Çığ düştüğünde", chunk, StringComparison.Ordinal);
            Assert.EndsWith("üşüyerek yedi.", chunk, StringComparison.Ordinal);
        });
    }

    [Fact]
    public void A_sentence_longer_than_the_limit_is_split_at_word_boundaries()
    {
        var words = Enumerable.Range(1, 60).Select(i => $"kelime{i:00}").ToList();

        var chunks = MarkdownChunker.Split(string.Join(" ", words), chunkSize: 100, overlap: 0);

        Assert.All(chunks, chunk => Assert.InRange(chunk.Length, 1, 100));
        Assert.Equal(words, chunks.SelectMany(chunk => chunk.Split(' ')));
    }

    [Fact]
    public void A_single_word_longer_than_the_limit_is_cut_without_losing_characters()
    {
        var word = new string('ş', 250);

        var chunks = MarkdownChunker.Split(word, chunkSize: 100, overlap: 0);

        Assert.Equal([100, 100, 50], chunks.Select(chunk => chunk.Length));
        Assert.Equal(word, string.Concat(chunks));
    }

    [Fact]
    public void Splitting_always_terminates_when_the_overlap_is_almost_the_chunk_size()
    {
        var text = string.Join(" ", Enumerable.Range(1, 50).Select(i => $"Cümle {i} biter."));

        var chunks = MarkdownChunker.Split(text, chunkSize: 60, overlap: 59);

        Assert.InRange(chunks.Count, 2, 200);
        Assert.Contains("Cümle 50 biter.", chunks[^1], StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(100, -1)]
    [InlineData(100, 100)]
    public void Invalid_sizes_are_rejected(int chunkSize, int overlap)
    {
        Assert.ThrowsAny<ArgumentOutOfRangeException>(() => MarkdownChunker.Split("metin", chunkSize, overlap));
    }

    [Fact]
    public void Real_corpus_sections_fit_in_one_chunk_at_the_default_size()
    {
        var sections = PolicyCorpus.PolicyFiles
            .Select(file => PolicyDocumentParser.Parse(Path.GetFileName(file), File.ReadAllText(file)).Value)
            .SelectMany(document => document.Sections)
            .ToList();

        Assert.All(sections, section => Assert.Single(MarkdownChunker.Split(section.Content, 1200, 200)));
    }
}
