using TripWise.AI.Rag;
using TripWise.Application.Features.Knowledge;
using TripWise.Infrastructure.Knowledge;

namespace TripWise.UnitTests.Knowledge;

public sealed class RagAnswerLogicTests
{
    private static readonly PolicyChunkHit[] Hits =
    [
        Hit("poyraz-bagaj.md", "Ücretsiz bagaj hakkı"),
        Hit("poyraz-bagaj.md", "Fazla bagaj ücreti"),
        Hit("ege-yildizi-bagaj.md", "Ücretsiz bagaj hakkı"),
    ];

    [Fact]
    public void Cited_numbers_are_mapped_to_sections_in_the_order_the_model_gave()
    {
        var sources = KnowledgeAnswerService.SelectSources([3, 1], Hits);

        Assert.Equal(
            [("ege-yildizi-bagaj.md", "Ücretsiz bagaj hakkı"), ("poyraz-bagaj.md", "Ücretsiz bagaj hakkı")],
            sources.Select(s => (s.FileName, s.Section)));
    }

    [Fact]
    public void Out_of_range_and_repeated_numbers_are_ignored()
    {
        var sources = KnowledgeAnswerService.SelectSources([0, 2, 2, 7, -1], Hits);

        Assert.Equal("Fazla bagaj ücreti", Assert.Single(sources).Section);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(new int[0])]
    [InlineData(new[] { 9 })]
    public void An_answer_without_valid_citations_falls_back_to_the_best_hits(int[]? cited)
    {
        var sources = KnowledgeAnswerService.SelectSources(cited, Hits);

        Assert.Equal(["Ücretsiz bagaj hakkı", "Fazla bagaj ücreti"], sources.Select(s => s.Section));
    }

    [Fact]
    public void Two_chunks_of_the_same_section_are_shown_as_one_source()
    {
        PolicyChunkHit[] hits = [Hit("a.md", "Bölüm"), Hit("a.md", "Bölüm"), Hit("a.md", "Başka")];

        Assert.Equal(2, KnowledgeAnswerService.SelectSources([1, 2, 3], hits).Count);
    }

    [Fact]
    public void Model_reply_is_parsed_from_plain_or_fenced_json()
    {
        var plain = RagModelReply.TryParse("""{"answerable": true, "answer": "30 kg.", "sources": [1]}""");
        var fenced = RagModelReply.TryParse("```json\n{\"answerable\": false, \"answer\": \"Bilgi yok.\", \"sources\": []}\n```");

        Assert.True(plain!.Answerable);
        Assert.Equal("30 kg.", plain.Answer);
        Assert.Equal([1], plain.Sources);
        Assert.False(fenced!.Answerable);
        Assert.Empty(fenced.Sources!);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Poyraz Turizm'de 30 kg ücretsizdir.")]
    [InlineData("{ bozuk json")]
    [InlineData("""{"answerable": true, "answer": "  ", "sources": []}""")]
    public void Unusable_model_output_is_rejected(string? text)
    {
        Assert.Null(RagModelReply.TryParse(text));
    }

    [Theory]
    [InlineData("Öğrenci indirimi var mı?", RefusalMessages.Turkish)]
    [InlineData("bagaj hakkim ne kadar", RefusalMessages.Turkish)]
    [InlineData("poyrazda bisikleti otobuse verebiliyomuyuz ucreti nekadar", RefusalMessages.Turkish)]
    [InlineData("kedimi goturcem kac para", RefusalMessages.Turkish)]
    [InlineData("Is there a student discount?", RefusalMessages.English)]
    [InlineData("How much luggage can I bring", RefusalMessages.English)]
    public void Refusal_is_written_in_the_language_of_the_question(string question, string expected)
    {
        Assert.Equal(expected, RefusalMessages.For(question));
    }

    [Theory]
    [InlineData("Bagaj hakkı 30 kg'dır. [1]", "Bagaj hakkı 30 kg'dır.")]
    [InlineData("Hayır [2], kabul edilmez.", "Hayır, kabul edilmez.")]
    [InlineData("Kesinti %20'dir. sources: [1]", "Kesinti %20'dir.")]
    [InlineData("İade 5 iş günü [1, 3] içinde yapılır.", "İade 5 iş günü içinde yapılır.")]
    [InlineData("Kesinti %20'dir.", "Kesinti %20'dir.")]
    public void Citation_markers_are_removed_from_the_answer_text(string answer, string expected)
    {
        Assert.Equal(expected, KnowledgeAnswerService.StripCitationMarkers(answer));
    }

    [Fact]
    public void Prompt_numbers_the_sources_and_repeats_the_language_reminder_after_the_question()
    {
        var messages = RagPrompt.Build("  Bagaj hakkım kaç kg?  ", Hits);
        var user = messages[1].Text;

        Assert.Equal(2, messages.Count);
        Assert.Contains("[1] Poyraz Turizm Bagaj Politikası - Ücretsiz bagaj hakkı", user, StringComparison.Ordinal);
        Assert.Contains("[3] ", user, StringComparison.Ordinal);
        Assert.True(
            user.IndexOf("sorunun yazıldığı dilde", StringComparison.Ordinal) > user.IndexOf("SORU: Bagaj hakkım kaç kg?", StringComparison.Ordinal),
            "Dil hatırlatması sorudan sonra gelmeli.");
    }

    // ---- Ingestion: chunk drafts and content hash ----

    [Fact]
    public void Chunks_never_cross_a_section_boundary_and_carry_their_section_heading()
    {
        var longText = string.Join(" ", Enumerable.Repeat("Bu bölüm uzun bir açıklama içerir.", 30));
        var document = new PolicyDocument("x.md", "Belge", "poyraz", "faq", "1.0", null,
        [
            new PolicySection("Birinci", longText),
            new PolicySection("İkinci", "Kısa ikinci bölüm."),
        ]);

        var drafts = PolicyIngestionService.BuildChunks(document, new KnowledgeOptions { ChunkSize = 300, ChunkOverlap = 60 });

        Assert.True(drafts.Count(d => d.Section == "Birinci") > 1);
        Assert.Equal("Kısa ikinci bölüm.", Assert.Single(drafts, d => d.Section == "İkinci").Content);
        Assert.All(drafts.Where(d => d.Section == "Birinci"), d => Assert.DoesNotContain("ikinci", d.Content, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Heading_is_added_to_the_embedded_text_but_not_to_the_stored_content()
    {
        var document = new PolicyDocument("x.md", "Poyraz Turizm Bagaj Politikası", "poyraz", null, null, null, [new PolicySection("El bagajı", "8 kg'a kadar.")]);

        var withHeading = Assert.Single(PolicyIngestionService.BuildChunks(document, new KnowledgeOptions { EmbedHeadings = true }));
        var withoutHeading = Assert.Single(PolicyIngestionService.BuildChunks(document, new KnowledgeOptions { EmbedHeadings = false }));

        Assert.Equal("8 kg'a kadar.", withHeading.Content);
        Assert.Equal("Poyraz Turizm Bagaj Politikası - El bagajı\n8 kg'a kadar.", withHeading.EmbeddingText);
        Assert.Equal("8 kg'a kadar.", withoutHeading.EmbeddingText);
    }

    [Fact]
    public void Content_hash_ignores_line_endings_but_changes_with_content_settings_or_model()
    {
        var settings = new KnowledgeOptions();
        var hash = PolicyIngestionService.ComputeHash("a\nb", settings, "bge-m3");

        Assert.Equal(64, hash.Length);
        Assert.Equal(hash, PolicyIngestionService.ComputeHash("a\r\nb", settings, "bge-m3"));
        Assert.NotEqual(hash, PolicyIngestionService.ComputeHash("a\nc", settings, "bge-m3"));
        Assert.NotEqual(hash, PolicyIngestionService.ComputeHash("a\nb", settings, "baska-model"));
        Assert.NotEqual(hash, PolicyIngestionService.ComputeHash("a\nb", new KnowledgeOptions { ChunkSize = 400 }, "bge-m3"));
        Assert.NotEqual(hash, PolicyIngestionService.ComputeHash("a\nb", new KnowledgeOptions { EmbedHeadings = false }, "bge-m3"));
    }

    // ---- Hybrid fusion ----

    [Fact]
    public void Hybrid_fusion_lifts_a_chunk_that_matches_the_words_of_the_question()
    {
        // Rows sorted by distance: in the vector ranking the "kedi" chunk is 3rd.
        List<SqlPolicySearch.ChunkRow> rows =
        [
            Row("Ücretsiz bagaj hakkı", "Toplam 30 kg ücretsiz bagaj hakkı vardır.", 0.30),
            Row("El bagajı", "8 kg'a kadar bir el bagajı alınabilir.", 0.31),
            Row("Evcil hayvan taşıma", "Yalnızca kedi ve küçük ırk köpek taşınır.", 0.32),
        ];

        var hits = SqlPolicySearch.FuseWithLexical("kedi götürebilir miyim", rows, new KnowledgeOptions(), topK: 2);

        // "kedi" appears only in the third chunk: 1st in the lexical ranking, 3rd in the vector one → 1st in the fusion.
        Assert.Equal(["Evcil hayvan taşıma", "Ücretsiz bagaj hakkı"], hits.Select(h => h.Section));
        Assert.Equal(0.68, hits[0].Similarity, precision: 6);
        Assert.Equal((1.0 / 63) + (1.0 / 61), hits[0].Score, precision: 12);
    }

    [Fact]
    public void Hybrid_fusion_equals_vector_order_when_no_word_matches()
    {
        List<SqlPolicySearch.ChunkRow> rows = [Row("A", "bir", 0.1), Row("B", "iki", 0.2), Row("C", "üç", 0.3)];

        var hits = SqlPolicySearch.FuseWithLexical("öğrenci indirimi", rows, new KnowledgeOptions(), topK: 3);

        Assert.Equal(["A", "B", "C"], hits.Select(h => h.Section));
    }

    private static PolicyChunkHit Hit(string file, string section) =>
        new("içerik", file, file.StartsWith("poyraz", StringComparison.Ordinal) ? "Poyraz Turizm Bagaj Politikası" : "Ege Yıldızı Bagaj Politikası", section, "poyraz", "baggage", 0.7, 0.7);

    private static SqlPolicySearch.ChunkRow Row(string section, string content, double distance) =>
        new(content, section, "poyraz-bagaj.md", "Poyraz Turizm Bagaj Politikası", "baggage", "poyraz", distance);
}
