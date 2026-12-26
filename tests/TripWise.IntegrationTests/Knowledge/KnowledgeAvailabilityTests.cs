using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using TripWise.Application.Common.Security;
using TripWise.IntegrationTests.Infrastructure;

namespace TripWise.IntegrationTests.Knowledge;

/// <summary>
/// Behavior while Ollama is down. No fake model: the real OllamaSharp client tries to connect to a port nobody is
/// listening on. Expected: the API starts, the health check passes, the RAG endpoints return a 503 ProblemDetails.
/// </summary>
[Collection(IntegrationTestGroup.Name)]
public sealed class KnowledgeAvailabilityTests(TripWiseApiFactory factory) : IAsyncLifetime
{
    // 127.0.0.1:9 (discard): the connection is refused immediately. The OLLAMA_BASE_URL key takes precedence over Ai:OllamaBaseUrl.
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
        // The application comes up even though ingestion at startup is enabled (and will fail).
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

        // Internal details (address, port, exception text) do not leak to the client.
        Assert.DoesNotContain("127.0.0.1", problem.GetRawText(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Ingest_returns_503_and_writes_nothing()
    {
        var response = await _host.ClientAs(Roles.Admin).PostAsync("/api/knowledge/ingest", null, Ct);

        // If the background ingestion from startup is running at the same time, 409 is a valid outcome too; neither writes data.
        Assert.Contains(response.StatusCode, new[] { HttpStatusCode.ServiceUnavailable, HttpStatusCode.Conflict });
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(0, await _host.QueryAsync(db => db.KnowledgeDocuments.CountAsync(Ct)));
    }
}
