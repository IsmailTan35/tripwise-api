using System.Net;
using TripWise.IntegrationTests.Infrastructure;

namespace TripWise.IntegrationTests.Platform;

[Collection(IntegrationTestGroup.Name)]
public sealed class ErrorHandlingTests(TripWiseApiFactory factory)
{
    private readonly HttpClient _client = factory.CreateAnonymousClient();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Result_failure_becomes_problem_details_with_matching_status()
    {
        var response = await _client.GetAsync("/_probe/conflict", Ct);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);

        var problem = await response.ReadProblemAsync();
        Assert.Equal("probe.conflict", problem.GetProperty("code").GetString());
        Assert.Equal("Çakışma", problem.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Domain_exception_becomes_422_with_domain_code()
    {
        var response = await _client.GetAsync("/_probe/domain-error", Ct);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal("seat_not_available", (await response.ReadProblemAsync()).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Unexpected_exception_becomes_500_without_leaking_details()
    {
        var response = await _client.GetAsync("/_probe/crash", Ct);
        var raw = await response.Content.ReadAsStringAsync(Ct);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal("server.unexpected", (await response.ReadProblemAsync()).GetProperty("code").GetString());
        Assert.DoesNotContain("gizli iç ayrıntı", raw, StringComparison.Ordinal);
        Assert.DoesNotContain("ProbeController", raw, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Unknown_route_returns_404_problem_details()
    {
        var response = await _client.GetAsync("/api/does-not-exist", Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        await response.ReadProblemAsync();
    }
}
