using System.Net;
using System.Net.Http.Json;
using TripWise.Application.Common.Paging;
using TripWise.Application.Features.Stations;
using TripWise.IntegrationTests.Infrastructure;

namespace TripWise.IntegrationTests.Stations;

/// <summary>
/// End-to-end test of the sample feature: HTTP request → controller → service → EF Core → real SQL Server.
/// It is the template for the integration tests of new features.
/// </summary>
[Collection(IntegrationTestGroup.Name)]
public sealed class StationsEndpointTests(TripWiseApiFactory factory)
{
    private readonly HttpClient _client = factory.CreateAnonymousClient();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task List_returns_seeded_stations_in_paged_envelope_sorted_by_city()
    {
        var page = await _client.GetFromJsonAsync<PagedResult<StationDto>>("/api/stations", Ct);

        Assert.NotNull(page);
        Assert.Equal(9, page.TotalCount);
        Assert.Equal(1, page.Page);
        Assert.Equal(PageRequest.DefaultPageSize, page.PageSize);
        Assert.Equal(9, page.Items.Count);
        Assert.Equal(
            ["Adana", "Ankara", "Antalya", "Bursa", "Eskişehir", "İstanbul", "İzmir", "Konya"],
            page.Items.Select(s => s.City).Distinct());
    }

    [Fact]
    public async Task List_uses_camel_case_json_contract()
    {
        var json = await (await _client.GetAsync("/api/stations?pageSize=1", Ct)).ReadJsonAsync();

        Assert.Equal(1, json.GetProperty("items").GetArrayLength());
        Assert.Equal(9, json.GetProperty("totalCount").GetInt32());
        Assert.Equal(1, json.GetProperty("pageSize").GetInt32());
        Assert.True(json.GetProperty("items")[0].TryGetProperty("city", out _));
    }

    [Theory]
    [InlineData("İzmir")]
    [InlineData("izmir")]
    [InlineData("IZMIR")]
    public async Task City_filter_ignores_case_and_turkish_accents(string city)
    {
        var page = await _client.GetFromJsonAsync<PagedResult<StationDto>>($"/api/stations?city={Uri.EscapeDataString(city)}", Ct);

        var station = Assert.Single(page!.Items);
        Assert.Equal("İzmir", station.City);
        Assert.Equal("İzmir Otogarı", station.Name);
    }

    [Fact]
    public async Task Search_matches_city_or_station_name()
    {
        var byCity = await _client.GetFromJsonAsync<PagedResult<StationDto>>("/api/stations?search=istanbul", Ct);
        var byName = await _client.GetFromJsonAsync<PagedResult<StationDto>>("/api/stations?search=asti", Ct);

        Assert.Equal(2, byCity!.TotalCount);
        Assert.Equal("AŞTİ", Assert.Single(byName!.Items).Name);
    }

    [Fact]
    public async Task Paging_returns_requested_slice()
    {
        var second = await _client.GetFromJsonAsync<PagedResult<StationDto>>("/api/stations?page=2&pageSize=4", Ct);

        Assert.Equal(4, second!.Items.Count);
        Assert.Equal(9, second.TotalCount);
        Assert.Equal("Eskişehir", second.Items[0].City);
    }

    [Fact]
    public async Task Invalid_paging_returns_validation_problem_details()
    {
        var response = await _client.GetAsync("/api/stations?pageSize=0&page=0", Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        var problem = await response.ReadProblemAsync();
        var errors = problem.GetProperty("errors");

        Assert.Contains("1 ile 100", errors.GetProperty("pageSize")[0].GetString());
        Assert.True(errors.TryGetProperty("page", out _));
        Assert.Equal("validation.failed", problem.GetProperty("code").GetString());
    }

    [Fact]
    public async Task Unparsable_query_value_returns_the_same_validation_shape()
    {
        var response = await _client.GetAsync("/api/stations?page=abc", Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        var problem = await response.ReadProblemAsync();

        Assert.True(problem.GetProperty("errors").TryGetProperty("page", out _));
        Assert.Equal("validation.failed", problem.GetProperty("code").GetString());
    }

    [Fact]
    public async Task GetById_returns_station()
    {
        var page = await _client.GetFromJsonAsync<PagedResult<StationDto>>("/api/stations?city=Ankara", Ct);
        var expected = Assert.Single(page!.Items);

        var station = await _client.GetFromJsonAsync<StationDto>($"/api/stations/{expected.Id}", Ct);

        Assert.Equal(expected, station);
    }

    [Fact]
    public async Task GetById_unknown_id_returns_404_problem_details_with_code()
    {
        var response = await _client.GetAsync($"/api/stations/{Guid.NewGuid()}", Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);

        var problem = await response.ReadProblemAsync();

        Assert.Equal("station.not_found", problem.GetProperty("code").GetString());
        Assert.True(problem.TryGetProperty("traceId", out _));
    }
}
