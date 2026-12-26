using System.Net;
using TripWise.IntegrationTests.Infrastructure;

namespace TripWise.IntegrationTests.Platform;

[Collection(IntegrationTestGroup.Name)]
public sealed class HealthAndDocsTests(TripWiseApiFactory factory)
{
    private readonly HttpClient _client = factory.CreateAnonymousClient();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Live_returns_200_without_checking_dependencies()
    {
        var response = await _client.GetAsync("/health/live", Ct);
        var body = await response.ReadJsonAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Healthy", body.GetProperty("status").GetString());
        Assert.Empty(body.GetProperty("checks").EnumerateObject());
    }

    [Fact]
    public async Task Ready_checks_sql_server_and_redis()
    {
        var response = await _client.GetAsync("/health/ready", Ct);
        var body = await response.ReadJsonAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Healthy", body.GetProperty("checks").GetProperty("sqlserver").GetProperty("status").GetString());
        Assert.Equal("Healthy", body.GetProperty("checks").GetProperty("redis").GetProperty("status").GetString());
    }

    [Fact]
    public async Task OpenApi_document_lists_endpoints_and_bearer_scheme()
    {
        var document = await (await _client.GetAsync("/openapi/v1.json", Ct)).ReadJsonAsync();

        Assert.Equal("TripWise API", document.GetProperty("info").GetProperty("title").GetString());
        Assert.True(document.GetProperty("paths").TryGetProperty("/api/stations", out var stations));
        Assert.True(document.GetProperty("paths").TryGetProperty("/api/stations/{id}", out _));

        var bearer = document.GetProperty("components").GetProperty("securitySchemes").GetProperty("Bearer");
        Assert.Equal("http", bearer.GetProperty("type").GetString());
        Assert.Equal("bearer", bearer.GetProperty("scheme").GetString());

        // A public endpoint carries no security requirement; one with [Authorize] does.
        Assert.False(stations.GetProperty("get").TryGetProperty("security", out _));
        var secured = document.GetProperty("paths").GetProperty("/_probe/whoami").GetProperty("get").GetProperty("security");
        Assert.True(secured[0].TryGetProperty("Bearer", out _));
    }

    [Fact]
    public async Task Swagger_ui_is_served()
    {
        var response = await _client.GetAsync("/swagger/index.html", Ct);
        var html = await response.Content.ReadAsStringAsync(Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("swagger-ui", html, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Cors_allows_web_origin_and_rejects_others()
    {
        using var allowed = new HttpRequestMessage(HttpMethod.Options, "/api/stations");
        allowed.Headers.Add("Origin", "http://localhost:3100");
        allowed.Headers.Add("Access-Control-Request-Method", "GET");

        using var denied = new HttpRequestMessage(HttpMethod.Options, "/api/stations");
        denied.Headers.Add("Origin", "http://evil.example");
        denied.Headers.Add("Access-Control-Request-Method", "GET");

        var allowedResponse = await _client.SendAsync(allowed, Ct);
        var deniedResponse = await _client.SendAsync(denied, Ct);

        Assert.Equal(["http://localhost:3100"], allowedResponse.Headers.GetValues("Access-Control-Allow-Origin"));
        Assert.False(deniedResponse.Headers.Contains("Access-Control-Allow-Origin"));
    }
}
