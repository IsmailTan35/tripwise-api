using System.Net;
using System.Net.Http.Json;
using TripWise.Application.Common.Security;
using TripWise.Application.Features.Knowledge;
using TripWise.IntegrationTests.Infrastructure;

namespace TripWise.IntegrationTests.Knowledge;

/// <summary>
/// Search and answer endpoints: <c>VECTOR_DISTANCE</c> on real SQL Server, with the fake embedding and the fake chat model.
/// Because the fake embedding relies on word overlap, the questions are written with words from the document; semantic
/// accuracy is measured with the real model in the evaluation runner.
/// </summary>
[Collection(IntegrationTestGroup.Name)]
public sealed class KnowledgeSearchAndAskTests(TripWiseApiFactory factory) : IAsyncLifetime
{
    private const string SearchUrl = "/api/knowledge/search";
    private const string AskUrl = "/api/knowledge/ask";

    // With the fake embedding an unrelated question gives a similarity of 0 and a related one above 0.3; the threshold sits between the two.
    private static readonly Dictionary<string, string> Settings = new() { ["Knowledge:MinSimilarity"] = "0.2" };

    private readonly KnowledgeTestHost _host = new(factory, Settings);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        await KnowledgeTestHost.ClearKnowledgeAsync(factory);
        var response = await _host.ClientAs(Roles.Admin).PostAsync("/api/knowledge/ingest", null, Ct);
        response.EnsureSuccessStatusCode();
    }

    public async ValueTask DisposeAsync()
    {
        await _host.DisposeAsync();
        await KnowledgeTestHost.ClearKnowledgeAsync(factory);
    }

    [Fact]
    public async Task Search_and_ask_require_a_signed_in_user()
    {
        var body = new { question = "Bagaj hakkı kaç kg?" };

        Assert.Equal(HttpStatusCode.Unauthorized, (await _host.Anonymous().PostAsJsonAsync(SearchUrl, body, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _host.Anonymous().PostAsJsonAsync(AskUrl, body, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _host.ClientAs(Roles.Passenger).PostAsJsonAsync(SearchUrl, body, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _host.ClientAs(Roles.Passenger).PostAsJsonAsync(AskUrl, body, Ct)).StatusCode);
    }

    [Fact]
    public async Task Search_returns_the_matching_section_with_its_source_fields()
    {
        var result = await SearchAsync("Poyraz Turizm evcil hayvan taşıma: kedi ve küçük ırk köpek kafes ağırlık", "poyraz");

        var top = result.Hits[0];
        Assert.Equal("poyraz-bagaj.md", top.FileName);
        Assert.Equal("Poyraz Turizm Bagaj Politikası", top.DocumentTitle);
        Assert.Equal("Evcil hayvan taşıma", top.Section);
        Assert.Equal("poyraz", top.Company);
        Assert.Equal("baggage", top.Category);
        Assert.Contains("150 TL", top.Content, StringComparison.Ordinal);

        Assert.Equal(6, result.Hits.Count);
        Assert.Equal(top.Similarity, result.BestSimilarity);
        Assert.True(result.IsAnswerable);
        Assert.InRange(top.Similarity, 0.2, 1.0);

        // The results are in descending order of similarity.
        Assert.Equal(result.Hits.Select(h => h.Similarity).OrderByDescending(s => s), result.Hits.Select(h => h.Similarity));
    }

    [Theory]
    [InlineData("poyraz", new[] { "poyraz", "tripwise" })]
    [InlineData("ege-yildizi", new[] { "ege-yildizi", "tripwise" })]
    [InlineData("BOZKIR", new[] { "bozkir", "tripwise" })]
    [InlineData("tripwise", new[] { "tripwise" })]
    public async Task Company_filter_returns_only_that_company_and_platform_documents(string company, string[] allowed)
    {
        // A general question that appears in every company's document: without the filter, chunks would come from all three companies.
        var result = await SearchAsync("ücretsiz bagaj hakkı kaç kg, iptal kesinti oranı, rezervasyon ödeme", company, topK: 20);

        Assert.NotEmpty(result.Hits);
        Assert.All(result.Hits, hit => Assert.Contains(hit.Company, allowed));
        Assert.Contains(result.Hits, hit => hit.Company == allowed[0]);
    }

    [Fact]
    public async Task Without_a_company_every_company_can_be_returned()
    {
        var result = await SearchAsync("ücretsiz bagaj hakkı kaç kg, iptal kesinti oranı, rezervasyon ödeme süresi asistan", company: null, topK: 20);

        Assert.Equal(["bozkir", "ege-yildizi", "poyraz", "tripwise"], result.Hits.Select(h => h.Company).Distinct().Order());
    }

    [Fact]
    public async Task The_same_question_gets_a_different_companys_rule_depending_on_the_filter()
    {
        const string question = "ücretsiz bagaj hakkı toplam kaç kg";

        var poyraz = await SearchAsync(question, "poyraz", topK: 1);
        var ege = await SearchAsync(question, "ege-yildizi", topK: 1);

        Assert.Contains("30 kg", poyraz.Hits[0].Content, StringComparison.Ordinal);
        Assert.Contains("25 kg", ege.Hits[0].Content, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Unknown_company_is_a_validation_error()
    {
        var response = await _host.ClientAs(Roles.Passenger).PostAsJsonAsync(SearchUrl, new { question = "bagaj hakkı", company = "metro" }, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("knowledge.unknown_company", (await response.ReadProblemAsync()).GetProperty("code").GetString());
    }

    [Theory]
    [InlineData("""{"question": ""}""", "question")]
    [InlineData("""{"question": "ab"}""", "question")]
    [InlineData("""{"question": "bagaj hakkı", "topK": 0}""", "topK")]
    [InlineData("""{"question": "bagaj hakkı", "topK": 500}""", "topK")]
    public async Task Invalid_search_request_returns_validation_problem(string json, string field)
    {
        using var content = new StringContent(json, System.Text.Encoding.UTF8, "application/json");
        var response = await _host.ClientAs(Roles.Passenger).PostAsync(SearchUrl, content, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True((await response.ReadProblemAsync()).GetProperty("errors").TryGetProperty(field, out _));
    }

    [Fact]
    public async Task Question_unrelated_to_the_corpus_is_marked_unanswerable_by_the_threshold()
    {
        var result = await SearchAsync("zürafa hortum uzay mekiği", company: null);

        Assert.False(result.IsAnswerable);
        Assert.True(result.BestSimilarity < 0.2);
    }

    [Fact]
    public async Task Hybrid_search_ranks_the_chunk_that_contains_the_rare_word_first()
    {
        await using var hybrid = new KnowledgeTestHost(factory, new Dictionary<string, string> { ["Knowledge:HybridSearch"] = "true" });

        var response = await hybrid.ClientAs(Roles.Passenger).PostAsJsonAsync(SearchUrl, new { question = "sörf tahtası taşınır mı", topK = 3 }, Ct);
        var result = await response.Content.ReadFromJsonAsync<PolicySearchResult>(KnowledgeTestHost.Json, Ct);

        Assert.Equal(3, result!.Hits.Count);
        Assert.Equal(("ege-yildizi-bagaj.md", "Bisiklet ve büyük eşya"), (result.Hits[0].FileName, result.Hits[0].Section));

        // In hybrid mode the ranking score is RRF (at most 2/61); the similarity is returned separately.
        Assert.InRange(result.Hits[0].Score, 0.0, 2.0 / 61);
        Assert.InRange(result.Hits[0].Similarity, 0.0, 1.0);
    }

    [Fact]
    public async Task Ask_returns_the_model_answer_with_the_sections_it_cited()
    {
        _host.Chat.Reply = """{"answerable": true, "answer": "Poyraz Turizm'de 30 kg ücretsizdir.", "sources": [1]}""";

        var answer = await AskAsync("Poyraz Turizm ücretsiz bagaj hakkı toplam kaç kg?", "poyraz");

        Assert.True(answer.Answered);
        Assert.Equal("Poyraz Turizm'de 30 kg ücretsizdir.", answer.Answer);

        var source = Assert.Single(answer.Sources);
        Assert.Equal("poyraz-bagaj.md", source.FileName);
        Assert.Equal("Poyraz Turizm Bagaj Politikası", source.DocumentTitle);
        Assert.Equal("Ücretsiz bagaj hakkı", source.Section);
        Assert.Equal("poyraz", source.Company);
        Assert.Equal("fake-chat", answer.Diagnostics.Model);
        Assert.Null(answer.Diagnostics.RefusedBy);

        // The prompt sent to the model: numbered sources, the question and a language reminder at the end; the output is constrained to a JSON schema.
        var user = Assert.Single(_host.Chat.Calls)[1].Text;
        Assert.Contains("[1] Poyraz Turizm Bagaj Politikası - Ücretsiz bagaj hakkı", user, StringComparison.Ordinal);
        Assert.Contains("30 kg", user, StringComparison.Ordinal);
        Assert.Contains("SORU: Poyraz Turizm ücretsiz bagaj hakkı toplam kaç kg?", user, StringComparison.Ordinal);
        Assert.EndsWith("Cevabı sorunun yazıldığı dilde ver.", user, StringComparison.Ordinal);
        Assert.NotNull(_host.Chat.LastOptions!.ResponseFormat);
        Assert.Equal(0f, _host.Chat.LastOptions.Temperature);
    }

    [Fact]
    public async Task Ask_below_the_threshold_says_it_does_not_know_without_calling_the_model()
    {
        var answer = await AskAsync("zürafa hortum uzay mekiği", company: null);

        Assert.False(answer.Answered);
        Assert.Empty(answer.Sources);
        Assert.Contains("belgelerde bilgi yok", answer.Answer, StringComparison.Ordinal);
        Assert.Equal("threshold", answer.Diagnostics.RefusedBy);
        Assert.Empty(_host.Chat.Calls);
    }

    [Fact]
    public async Task Ask_returns_no_sources_when_the_model_finds_no_answer_in_the_chunks()
    {
        _host.Chat.Reply = """{"answerable": false, "answer": "Belgelerde öğrenci indirimiyle ilgili bilgi yok.", "sources": [1, 2]}""";

        var answer = await AskAsync("Poyraz Turizm bilet iade kesinti öğrenci indirimi", "poyraz");

        Assert.False(answer.Answered);
        Assert.Empty(answer.Sources);
        // The fixed refusal text is returned, not the model's own sentence.
        Assert.StartsWith("Bu konuda elimdeki belgelerde bilgi yok", answer.Answer, StringComparison.Ordinal);
        Assert.Equal("model", answer.Diagnostics.RefusedBy);
        Assert.Single(_host.Chat.Calls);
    }

    [Fact]
    public async Task Ask_reports_503_when_the_model_reply_is_not_usable()
    {
        _host.Chat.Reply = "Üzgünüm, JSON üretemedim.";

        var response = await _host.ClientAs(Roles.Passenger).PostAsJsonAsync(AskUrl, new { question = "ücretsiz bagaj hakkı kaç kg" }, Ct);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("knowledge.invalid_model_reply", (await response.ReadProblemAsync()).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Ask_with_an_empty_question_is_rejected_before_any_model_call()
    {
        var response = await _host.ClientAs(Roles.Passenger).PostAsJsonAsync(AskUrl, new { question = "  " }, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True((await response.ReadProblemAsync()).GetProperty("errors").TryGetProperty("question", out _));
        Assert.Empty(_host.Chat.Calls);
        Assert.DoesNotContain("  ", _host.Embedder.EmbeddedTexts);
    }

    private async Task<PolicySearchResult> SearchAsync(string question, string? company, int? topK = null)
    {
        var response = await _host.ClientAs(Roles.Passenger).PostAsJsonAsync(SearchUrl, new { question, company, topK }, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<PolicySearchResult>(KnowledgeTestHost.Json, Ct))!;
    }

    private async Task<KnowledgeAnswer> AskAsync(string question, string? company)
    {
        var response = await _host.ClientAs(Roles.Passenger).PostAsJsonAsync(AskUrl, new { question, company }, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<KnowledgeAnswer>(KnowledgeTestHost.Json, Ct))!;
    }
}
