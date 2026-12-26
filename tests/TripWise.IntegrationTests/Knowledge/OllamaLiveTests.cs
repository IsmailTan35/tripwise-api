using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using TripWise.Application.Common.Security;
using TripWise.Application.Features.Knowledge;
using TripWise.Domain.Knowledge;
using TripWise.IntegrationTests.Infrastructure;

namespace TripWise.IntegrationTests.Knowledge;

/// <summary>
/// End-to-end smoke test of the pipeline with real models: real <c>bge-m3</c> embeddings, real SQL Server vector search,
/// a real <c>gemma3:4b</c> answer. Numeric measurement is not here but in the evaluation runner (eval/README.md).
/// </summary>
[Collection(IntegrationTestGroup.Name)]
[Trait("Category", "Ollama")]
public sealed class OllamaLiveTests(TripWiseApiFactory factory) : IAsyncLifetime
{
    private readonly KnowledgeTestHost _host = new(factory, useFakeModels: false, useRealCorpus: true);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => await KnowledgeTestHost.ClearKnowledgeAsync(factory);

    public async ValueTask DisposeAsync()
    {
        await _host.DisposeAsync();
        await KnowledgeTestHost.ClearKnowledgeAsync(factory);
    }

    [OllamaFact]
    public async Task Embedding_model_produces_vectors_of_the_column_dimension()
    {
        var embedder = _host.App.Services.GetRequiredService<IEmbeddingGenerator<string, Embedding<float>>>();

        var vector = await embedder.GenerateVectorAsync("Bagaj hakkım kaç kilo?", cancellationToken: Ct);

        Assert.Equal(KnowledgeChunk.EmbeddingDimensions, vector.Length);
        Assert.Equal("bge-m3", embedder.GetService<EmbeddingGeneratorMetadata>()!.DefaultModelId);
    }

    [OllamaFact]
    public async Task Real_corpus_is_ingested_once_and_the_second_run_embeds_nothing()
    {
        var admin = _host.ClientAs(Roles.Admin);

        var first = await (await admin.PostAsync("/api/knowledge/ingest", null, Ct)).Content.ReadFromJsonAsync<IngestionReport>(KnowledgeTestHost.Json, Ct);
        var second = await (await admin.PostAsync("/api/knowledge/ingest", null, Ct)).Content.ReadFromJsonAsync<IngestionReport>(KnowledgeTestHost.Json, Ct);

        Assert.Equal(11, first!.Added);
        Assert.Equal(0, first.Failed);
        Assert.True(first.ChunksEmbedded >= 50);
        Assert.Equal(11, second!.Unchanged);
        Assert.Equal(0, second.ChunksEmbedded);
        Assert.Equal(0, second.EmbeddingMs);
    }

    [OllamaFact]
    public async Task Paraphrased_question_finds_the_right_section_and_the_answer_cites_it()
    {
        (await _host.ClientAs(Roles.Admin).PostAsync("/api/knowledge/ingest", null, Ct)).EnsureSuccessStatusCode();
        var passenger = _host.ClientAs(Roles.Passenger);

        // "sırt çantası" does not appear in the document; semantic search must find the "El bagajı" section.
        var searchResponse = await passenger.PostAsJsonAsync(
            "/api/knowledge/search",
            new { question = "Poyraz otobüsüne yanıma alacağım sırt çantası en çok kaç kilo olabilir?", company = "poyraz" },
            Ct);
        var search = await searchResponse.Content.ReadFromJsonAsync<PolicySearchResult>(KnowledgeTestHost.Json, Ct);

        Assert.Equal(("poyraz-bagaj.md", "El bagajı"), (search!.Hits[0].FileName, search.Hits[0].Section));
        Assert.True(search.IsAnswerable);

        var askResponse = await passenger.PostAsJsonAsync(
            "/api/knowledge/ask",
            new { question = "Poyraz Turizm'de ücretsiz bagaj hakkım kaç kilo?", company = "poyraz" },
            Ct);
        Assert.Equal(HttpStatusCode.OK, askResponse.StatusCode);
        var answer = await askResponse.Content.ReadFromJsonAsync<KnowledgeAnswer>(KnowledgeTestHost.Json, Ct);

        Assert.True(answer!.Answered);
        Assert.Contains("30 kg", answer.Answer, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(answer.Sources, s => s is { FileName: "poyraz-bagaj.md", Section: "Ücretsiz bagaj hakkı" });
    }

    [OllamaFact]
    public async Task Question_outside_the_corpus_gets_no_answer_and_no_sources()
    {
        (await _host.ClientAs(Roles.Admin).PostAsync("/api/knowledge/ingest", null, Ct)).EnsureSuccessStatusCode();

        var response = await _host.ClientAs(Roles.Passenger).PostAsJsonAsync(
            "/api/knowledge/ask",
            new { question = "İstanbul'da bugün hava nasıl, yağmur yağacak mı?" },
            Ct);
        var answer = await response.Content.ReadFromJsonAsync<KnowledgeAnswer>(KnowledgeTestHost.Json, Ct);

        Assert.False(answer!.Answered);
        Assert.Empty(answer.Sources);
    }

    /// <summary>
    /// Three real questions to be shown in the interview are sent through the real endpoint (HTTP → controller → search → model) and
    /// the responses are written as is to <c>eval/reports/ask-endpoint-samples.md</c>.
    /// </summary>
    [OllamaFact]
    public async Task Three_demo_questions_are_answered_through_the_endpoint_and_recorded()
    {
        (await _host.ClientAs(Roles.Admin).PostAsync("/api/knowledge/ingest", null, Ct)).EnsureSuccessStatusCode();
        var passenger = _host.ClientAs(Roles.Passenger);

        (string Label, string Question, string? Company)[] questions =
        [
            ("Firma farkı", "Ege Yıldızı biletimi otobüs kalkmadan 15 saat önce iptal etsem param ne olur", "ege-yildizi"),
            ("İki belgeyi birleştiren", "Asistana Bozkır'dan koltuk ayırttırırsam ne kadar süre tutuluyor? Bir de ödedikten sonra kalkışa 10 saat kala vazgeçersem ne kesilir?", null),
            ("Derlemde olmayan", "Poyraz'da öğrenci indirimi var mı, yüzde kaç?", "poyraz"),
        ];

        var markdown = new System.Text.StringBuilder("# `POST /api/knowledge/ask` örnek yanıtları\n\n");
        markdown.Append("Gerçek Ollama (`bge-m3` + `gemma3:4b`) ve gerçek SQL Server ile, `OllamaLiveTests` tarafından üretildi.\n");

        foreach (var (label, question, company) in questions)
        {
            var response = await passenger.PostAsJsonAsync("/api/knowledge/ask", new { question, company }, Ct);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            var raw = await response.Content.ReadAsStringAsync(Ct);
            using var parsed = System.Text.Json.JsonDocument.Parse(raw);
            var pretty = System.Text.Json.JsonSerializer.Serialize(parsed.RootElement, PrettyJson);

            var requestJson = System.Text.Json.JsonSerializer.Serialize(new { question, company }, PrettyJson);

            markdown.Append("\n## ").Append(label).Append("\n\n");
            markdown.Append("İstek:\n\n```json\n").Append(requestJson).Append("\n```\n\n");
            markdown.Append("Yanıt:\n\n```json\n").Append(pretty).Append("\n```\n");
        }

        var reports = Path.Combine(KnowledgeTestHost.RealPoliciesDirectory, "..", "..", "eval", "reports");
        Directory.CreateDirectory(reports);
        await File.WriteAllTextAsync(Path.Combine(reports, "ask-endpoint-samples.md"), markdown.ToString(), Ct);
    }

    private static readonly System.Text.Json.JsonSerializerOptions PrettyJson = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };
}
