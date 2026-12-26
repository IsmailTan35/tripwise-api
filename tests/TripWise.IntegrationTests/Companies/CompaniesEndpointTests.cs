using System.Net.Http.Json;
using TripWise.Application.Common.Paging;
using TripWise.Application.Features.Companies;
using TripWise.IntegrationTests.Infrastructure;

namespace TripWise.IntegrationTests.Companies;

[Collection(IntegrationTestGroup.Name)]
public sealed class CompaniesEndpointTests(TripWiseApiFactory factory)
{
    private readonly HttpClient _client = factory.CreateAnonymousClient();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task List_is_public_and_returns_seeded_companies_with_slugs()
    {
        var page = await _client.GetFromJsonAsync<PagedResult<CompanyDto>>("/api/companies", Ct);

        Assert.NotNull(page);

        var bySlug = page.Items.ToDictionary(c => c.Slug, c => c.Name);
        Assert.Equal("Poyraz Turizm", bySlug["poyraz"]);
        Assert.Equal("Ege Yıldızı", bySlug["ege-yildizi"]);
        Assert.Equal("Bozkır Ekspres", bySlug["bozkir"]);

        // Ada göre sıralı.
        var names = page.Items.Select(c => c.Name).ToList();
        Assert.True(names.IndexOf("Bozkır Ekspres") < names.IndexOf("Ege Yıldızı"));
        Assert.True(names.IndexOf("Ege Yıldızı") < names.IndexOf("Poyraz Turizm"));
    }

    [Fact]
    public async Task List_supports_paging()
    {
        var page = await _client.GetFromJsonAsync<PagedResult<CompanyDto>>("/api/companies?pageSize=1&page=2", Ct);

        Assert.Single(page!.Items);
        Assert.True(page.TotalCount >= 3);
        Assert.Equal(2, page.Page);
    }
}
