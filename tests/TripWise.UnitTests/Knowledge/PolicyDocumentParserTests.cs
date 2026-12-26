using System.Text.Json;
using TripWise.Application.Features.Knowledge;

namespace TripWise.UnitTests.Knowledge;

public sealed class PolicyDocumentParserTests
{
    private static readonly string[] KnownCompanies = ["poyraz", "ege-yildizi", "bozkir", "tripwise"];

    private const string Sample =
        """
        ---
        title: "Poyraz Turizm İade ve İptal Kuralları"
        company: poyraz
        category: refund
        version: "1.0"
        effective_date: 2026-11-01
        ---

        ## İptal süreleri ve kesinti oranları

        Kalkışa 12 saat veya daha fazla varsa: kesintisiz iade.

        - Kalkışa 2 saatten az kaldıysa: iade yapılmaz.

        ## Biletin açığa alınması

        Açık bilet 90 gün içinde kullanılmalıdır.
        """;

    [Fact]
    public void Front_matter_fields_are_parsed_and_quotes_removed()
    {
        var document = PolicyDocumentParser.Parse("poyraz-iade-iptal.md", Sample).Value;

        Assert.Equal("poyraz-iade-iptal.md", document.FileName);
        Assert.Equal("Poyraz Turizm İade ve İptal Kuralları", document.Title);
        Assert.Equal("poyraz", document.Company);
        Assert.Equal("refund", document.Category);
        Assert.Equal("1.0", document.Version);
        Assert.Equal(new DateOnly(2026, 11, 1), document.EffectiveDate);
    }

    [Fact]
    public void Body_is_split_at_level_two_headings_and_keeps_lists_inside_their_section()
    {
        var document = PolicyDocumentParser.Parse("x.md", Sample).Value;

        Assert.Equal(["İptal süreleri ve kesinti oranları", "Biletin açığa alınması"], document.Sections.Select(s => s.Heading));
        Assert.StartsWith("Kalkışa 12 saat", document.Sections[0].Content, StringComparison.Ordinal);
        Assert.EndsWith("iade yapılmaz.", document.Sections[0].Content, StringComparison.Ordinal);
        Assert.Equal("Açık bilet 90 gün içinde kullanılmalıdır.", document.Sections[1].Content);
    }

    [Fact]
    public void Windows_line_endings_and_bom_give_the_same_result()
    {
        // The source file may be checked out with CRLF on Windows (core.autocrlf); normalize to LF first so the test does not depend on the file's line endings.
        var lf = Sample.Replace("\r\n", "\n", StringComparison.Ordinal);
        var windows = "\uFEFF" + lf.Replace("\n", "\r\n", StringComparison.Ordinal);

        var unix = PolicyDocumentParser.Parse("x.md", lf).Value;
        var crlf = PolicyDocumentParser.Parse("x.md", windows).Value;

        Assert.Equal(unix.Title, crlf.Title);
        Assert.Equal(unix.Sections, crlf.Sections);
    }

    [Fact]
    public void Text_before_the_first_heading_becomes_a_section_named_after_the_document()
    {
        var text = "---\ntitle: Genel\ncompany: tripwise\n---\nGiriş paragrafı.\n\n## Bölüm\n\nİçerik.";

        var document = PolicyDocumentParser.Parse("x.md", text).Value;

        Assert.Equal(["Genel", "Bölüm"], document.Sections.Select(s => s.Heading));
        Assert.Equal("Giriş paragrafı.", document.Sections[0].Content);
    }

    [Fact]
    public void Deeper_headings_stay_inside_the_section()
    {
        var text = "---\ntitle: T\ncompany: tripwise\n---\n## Bölüm\n\n### Alt başlık\n\nİçerik.";

        var section = Assert.Single(PolicyDocumentParser.Parse("x.md", text).Value.Sections);

        Assert.Equal("Bölüm", section.Heading);
        Assert.Contains("### Alt başlık", section.Content, StringComparison.Ordinal);
    }

    [Fact]
    public void Company_is_lower_cased_and_a_colon_inside_a_value_is_kept()
    {
        var text = "---\ntitle: Saat: 10:30 kuralı\ncompany: Poyraz\n---\n## B\n\nİçerik.";

        var document = PolicyDocumentParser.Parse("x.md", text).Value;

        Assert.Equal("Saat: 10:30 kuralı", document.Title);
        Assert.Equal("poyraz", document.Company);
    }

    [Theory]
    [InlineData("## Başlık\n\nÖn bilgi yok.", "ön bilgi")]
    [InlineData("---\ntitle: T\ncompany: poyraz\n\n## Kapanmamış", "kapatılmamış")]
    [InlineData("---\ncompany: poyraz\n---\n## B\n\nİçerik.", "'title'")]
    [InlineData("---\ntitle: T\n---\n## B\n\nİçerik.", "'company'")]
    [InlineData("---\ntitle: T\ncompany: poyraz\neffective_date: 01.11.2026\n---\n## B\n\nİçerik.", "effective_date")]
    [InlineData("---\ntitle: T\ncompany: poyraz\n---\n\n", "içerik yok")]
    public void Invalid_documents_are_rejected_with_a_reason(string text, string expectedReason)
    {
        var result = PolicyDocumentParser.Parse("bozuk.md", text);

        Assert.True(result.IsFailure);
        Assert.Equal("knowledge.invalid_document", result.Error.Code);
        Assert.Contains("bozuk.md", result.Error.Message, StringComparison.Ordinal);
        Assert.Contains(expectedReason, result.Error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Every_document_in_the_real_corpus_parses_with_complete_front_matter()
    {
        Assert.Equal(11, PolicyCorpus.PolicyFiles.Count);

        foreach (var file in PolicyCorpus.PolicyFiles)
        {
            var result = PolicyDocumentParser.Parse(Path.GetFileName(file), File.ReadAllText(file));

            Assert.True(result.IsSuccess, result.Error?.Message);
            Assert.Contains(result.Value.Company, KnownCompanies);
            Assert.False(string.IsNullOrWhiteSpace(result.Value.Category));
            Assert.NotNull(result.Value.EffectiveDate);
            Assert.NotEmpty(result.Value.Sections);
        }
    }

    /// <summary>
    /// Does every expected source (file + section) in the evaluation sets really exist in the corpus? If a document heading
    /// changes, this test breaks instead of the hit measurement silently dropping.
    /// </summary>
    [Theory]
    [InlineData("assistant_eval.jsonl")]
    [InlineData("retrieval_eval.jsonl")]
    public void Expected_sources_of_the_eval_sets_exist_in_the_corpus(string evalFile)
    {
        var sections = PolicyCorpus.PolicyFiles
            .Select(file => PolicyDocumentParser.Parse(Path.GetFileName(file), File.ReadAllText(file)).Value)
            .SelectMany(document => document.Sections.Select(section => (document.FileName, section.Heading)))
            .ToHashSet();

        var checkedSources = 0;

        foreach (var line in File.ReadLines(Path.Combine(PolicyCorpus.EvalDirectory, evalFile)).Where(l => !string.IsNullOrWhiteSpace(l)))
        {
            using var json = JsonDocument.Parse(line);

            foreach (var source in json.RootElement.GetProperty("expected_sources").EnumerateArray())
            {
                var expected = (source.GetProperty("file").GetString()!, source.GetProperty("section").GetString()!);
                Assert.True(sections.Contains(expected), $"{json.RootElement.GetProperty("id")}: derlemde yok: {expected}");
                checkedSources++;
            }
        }

        Assert.True(checkedSources > 0);
    }
}
