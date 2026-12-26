using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using TripWise.Application.Common.Security;
using TripWise.IntegrationTests.Infrastructure;

namespace TripWise.IntegrationTests.Knowledge;

/// <summary>
/// Ollama kapalıyken davranış. Sahte model yok: gerçek OllamaSharp istemcisi, kimsenin dinlemediği bir porta
/// bağlanmaya çalışır. Beklenen: API açılır, sağlık denetimi geçer, RAG uç noktaları 503 ProblemDetails döner.
/// </summary>
[Collection(IntegrationTestGroup.Name)]
public sealed class KnowledgeAvailabilityTests(TripWiseApiFactory factory) : IAsyncLifetime
{
    // 127.0.0.1:9 (discard): bağlantı hemen reddedilir. OLLAMA_BASE_URL anahtarı Ai:OllamaBaseUrl'in önüne geçer.
    private readonly KnowledgeTestHost _host = new(
        factory,
        new Dictionary<string, string>
        {
            ["OLLAMA_BASE_URL"] = "http://127.0.0.1:9",
            ["Ai:ConnectTimeoutSeconds"] = "2",
            ["Knowledge:IngestOnStartup"] = "true",
        },
        useFakeModels: false);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => await KnowledgeTestHost.ClearKnowledgeAsync(factory);

    public async ValueTask DisposeAsync()
    {
        await _host.DisposeAsync();
        await KnowledgeTestHost.ClearKnowledgeAsync(factory);
    }

    [Fact]
    public async Task Api_starts_and_serves_other_endpoints_while_ollama_is_down()
    {
        // Açılışta içe aktarma açık olduğu halde (ve başarısız olacağı halde) uygulama ayağa kalkar.
        var client = _host.Anonymous();

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health/live", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health/ready", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/stations", Ct)).StatusCode);
    }

    [Theory]
    [InlineData("/api/knowledge/search")]
    [InlineData("/api/knowledge/ask")]
    public async Task Search_and_ask_return_503_problem_details(string url)
    {
        var response = await _host.ClientAs(Roles.Passenger).PostAsJsonAsync(url, new { question = "Bagaj hakkım kaç kilo?" }, Ct);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);

        var problem = await response.ReadProblemAsync();
        Assert.Equal("knowledge.ai_unavailable", problem.GetProperty("code").GetString());
        Assert.Contains("ulaşılamıyor", problem.GetProperty("detail").GetString(), StringComparison.Ordinal);

        // İç ayrıntı (adres, port, exception metni) istemciye sızmaz.
        Assert.DoesNotContain("127.0.0.1", problem.GetRawText(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Ingest_returns_503_and_writes_nothing()
    {
        var response = await _host.ClientAs(Roles.Admin).PostAsync("/api/knowledge/ingest", null, Ct);

        // Açılıştaki arka plan içe aktarması aynı anda çalışıyorsa 409 da geçerli bir sonuçtur; ikisi de veri yazmaz.
        Assert.Contains(response.StatusCode, new[] { HttpStatusCode.ServiceUnavailable, HttpStatusCode.Conflict });
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(0, await _host.QueryAsync(db => db.KnowledgeDocuments.CountAsync(Ct)));
    }
}
