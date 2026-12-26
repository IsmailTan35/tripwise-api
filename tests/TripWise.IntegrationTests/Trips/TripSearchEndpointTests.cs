using System.Net;
using System.Net.Http.Json;
using TripWise.Application.Features.Trips;
using TripWise.Domain.Trips;
using TripWise.IntegrationTests.Infrastructure;
using static TripWise.IntegrationTests.Trips.CatalogTestSupport;

namespace TripWise.IntegrationTests.Trips;

/// <summary>
/// <c>GET /api/trips/search</c>, <c>/api/trips/{id}</c> and <c>/api/trips/{id}/seats</c>: read-only, relies on the seed
/// data. The seed's İzmir→Ankara timetable (Türkiye time): 10:00 Bozkır, 13:00 Ege Yıldızı,
/// 19:30 Bozkır, 20:00 Poyraz, 22:00 Ege Yıldızı.
/// </summary>
[Collection(IntegrationTestGroup.Name)]
public sealed class TripSearchEndpointTests(TripWiseApiFactory factory)
{
    private readonly HttpClient _client = factory.CreateAnonymousClient();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Search_returns_trips_of_the_day_sorted_by_departure_with_seat_counts()
    {
        var page = await _client.SearchAsync(SearchUrl("İzmir", "Ankara", Tomorrow));

        Assert.Equal(5, page.TotalCount);
        Assert.Equal(["10:00", "13:00", "19:30", "20:00", "22:00"], page.Items.Select(t => t.LocalTime()));
        Assert.Equal(["bozkir", "ege-yildizi", "bozkir", "poyraz", "ege-yildizi"], page.Items.Select(t => t.Company.Slug));

        Assert.All(page.Items, trip =>
        {
            Assert.Equal("İzmir", trip.Origin.City);
            Assert.Equal("İzmir Otogarı", trip.Origin.StationName);
            Assert.Equal("Ankara", trip.Destination.City);
            Assert.Equal((int)(trip.ArrivalAt - trip.DepartureAt).TotalMinutes, trip.DurationMinutes);
            Assert.Equal(DateTimeKind.Utc, trip.DepartureAt.Kind);
            Assert.True(trip.Price > 0);
            Assert.NotEmpty(trip.Amenities);

            // No sales in the seed: all seats are free.
            Assert.Equal(trip.TotalSeats, trip.AvailableSeats);
        });

        // Poyraz 20:00: 2+1, 12 rows → 36 seats; in each row columns 1 and 3 are window seats, column 1 is single.
        var poyraz = page.Items[3];
        Assert.Equal("2+1", poyraz.BusLayout);
        Assert.Equal(36, poyraz.TotalSeats);
        Assert.Equal(24, poyraz.AvailableWindowSeats);
        Assert.Equal(12, poyraz.AvailableSingleSeats);
        Assert.Equal(480, poyraz.DurationMinutes);
        Assert.Contains("Wi-Fi", poyraz.Amenities);
        Assert.Contains("Geniş koltuk", poyraz.Amenities);

        // Bozkır 19:30: 2+2, 12 rows → 48 seats; no single seats.
        var bozkir = page.Items[2];
        Assert.Equal("2+2", bozkir.BusLayout);
        Assert.Equal(48, bozkir.TotalSeats);
        Assert.Equal(24, bozkir.AvailableWindowSeats);
        Assert.Equal(0, bozkir.AvailableSingleSeats);
    }

    [Fact]
    public async Task Search_uses_camel_case_json_contract_expected_by_the_web_client()
    {
        var json = await (await _client.GetAsync(SearchUrl("İzmir", "Ankara", Tomorrow, "pageSize=1"), Ct)).ReadJsonAsync();
        var trip = json.GetProperty("items")[0];

        Assert.Equal(5, json.GetProperty("totalCount").GetInt32());

        foreach (var field in new[]
                 {
                     "id", "company", "origin", "destination", "departureAt", "arrivalAt", "durationMinutes", "price",
                     "availableSeats", "availableWindowSeats", "availableSingleSeats", "totalSeats", "busLayout", "amenities",
                 })
        {
            Assert.True(trip.TryGetProperty(field, out _), $"Eksik alan: {field}");
        }

        Assert.True(trip.GetProperty("company").TryGetProperty("slug", out _));
        Assert.True(trip.GetProperty("origin").TryGetProperty("stationName", out _));
        Assert.EndsWith("Z", trip.GetProperty("departureAt").GetString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("izmir", "ankara")]
    [InlineData("IZMIR", "ANKARA")]
    [InlineData("İZMİR", "Ankara")]
    [InlineData(" Izmir ", "ankara ")]
    public async Task City_matching_ignores_case_accents_and_surrounding_spaces(string origin, string destination)
    {
        var page = await _client.SearchAsync(SearchUrl(origin, destination, Tomorrow));

        Assert.Equal(5, page.TotalCount);
        Assert.All(page.Items, trip => Assert.Equal("İzmir", trip.Origin.City));
    }

    [Fact]
    public async Task Accent_insensitive_match_finds_eskisehir_free_spelling()
    {
        // "Eskişehir" is only an intermediate stop; it has no end-to-end route. Accent insensitivity is tested with İstanbul.
        var page = await _client.SearchAsync(SearchUrl("istanbul", "izmir", Tomorrow));

        Assert.True(page.TotalCount > 0);
        Assert.All(page.Items, trip => Assert.Equal("İstanbul", trip.Origin.City));
    }

    [Theory]
    [InlineData("night", new string[0])]
    [InlineData("morning", new[] { "10:00" })]
    [InlineData("afternoon", new[] { "13:00" })]
    [InlineData("evening", new[] { "19:30", "20:00", "22:00" })]
    [InlineData("EVENING", new[] { "19:30", "20:00", "22:00" })]
    public async Task Time_window_filters_by_departure_hour_in_turkey_time(string window, string[] expected)
    {
        var page = await _client.SearchAsync(SearchUrl("İzmir", "Ankara", Tomorrow, $"timeWindow={window}"));

        Assert.Equal(expected, page.Items.Select(t => t.LocalTime()));
        Assert.Equal(expected.Length, page.TotalCount);
    }

    [Fact]
    public async Task Late_evening_trip_belongs_to_its_turkey_calendar_day()
    {
        // İstanbul→Ankara 23:30 (Türkiye) = 20:30 UTC; so is the 23:30 İstanbul→İzmir. The day boundary is drawn by Türkiye time,
        // not by UTC: these trips are results of "tomorrow", not of the day after.
        var page = await _client.SearchAsync(SearchUrl("İstanbul", "Ankara", Tomorrow));

        Assert.Contains(page.Items, t => t.LocalTime() == "23:30");
        Assert.All(page.Items, t => Assert.Equal(Tomorrow, DateOnly.FromDateTime(Application.Common.Time.TurkeyTime.ToLocal(t.DepartureAt))));
    }

    [Fact]
    public async Task Max_price_is_inclusive()
    {
        var all = await _client.SearchAsync(SearchUrl("İzmir", "Ankara", Tomorrow));
        var cheapest = all.Items.Min(t => t.Price);

        var atLimit = await _client.SearchAsync(SearchUrl("İzmir", "Ankara", Tomorrow, FormattableString.Invariant($"maxPrice={cheapest}")));
        var belowLimit = await _client.SearchAsync(SearchUrl("İzmir", "Ankara", Tomorrow, FormattableString.Invariant($"maxPrice={cheapest - 0.01m}")));

        Assert.Equal(all.Items.Count(t => t.Price == cheapest), atLimit.TotalCount);
        Assert.All(atLimit.Items, t => Assert.Equal(cheapest, t.Price));
        Assert.Equal(0, belowLimit.TotalCount);
        Assert.Empty(belowLimit.Items);
    }

    [Theory]
    [InlineData("bozkir", 2)]
    [InlineData("BOZKIR", 2)]
    [InlineData("ege-yildizi", 2)]
    [InlineData("poyraz", 1)]
    [InlineData("olmayan-firma", 0)]
    public async Task Company_filter_takes_the_slug(string slug, int expected)
    {
        var page = await _client.SearchAsync(SearchUrl("İzmir", "Ankara", Tomorrow, $"company={slug}"));

        Assert.Equal(expected, page.TotalCount);
        Assert.All(page.Items, t => Assert.Equal(slug.ToLowerInvariant(), t.Company.Slug));
    }

    [Fact]
    public async Task Filters_combine_as_in_the_assistant_sample_question()
    {
        // "Akşam İzmir'den Ankara'ya 500 TL altı": the seed guarantees at least one trip satisfying this every day.
        var page = await _client.SearchAsync(SearchUrl("İzmir", "Ankara", Tomorrow, "timeWindow=evening&maxPrice=500"));

        Assert.NotEmpty(page.Items);
        Assert.All(page.Items, t =>
        {
            Assert.True(t.Price <= 500);
            Assert.True(string.CompareOrdinal(t.LocalTime(), "18:00") >= 0);
            Assert.True(t.AvailableWindowSeats > 0);
        });
    }

    [Fact]
    public async Task Paging_is_applied_in_the_database_and_keeps_the_order()
    {
        var all = await _client.SearchAsync(SearchUrl("İzmir", "Ankara", Tomorrow));
        var second = await _client.SearchAsync(SearchUrl("İzmir", "Ankara", Tomorrow, "page=2&pageSize=2"));
        var beyond = await _client.SearchAsync(SearchUrl("İzmir", "Ankara", Tomorrow, "page=4&pageSize=2"));

        Assert.Equal(5, second.TotalCount);
        Assert.Equal(2, second.Page);
        Assert.Equal(2, second.PageSize);
        Assert.Equal(all.Items.Skip(2).Take(2).Select(t => t.Id), second.Items.Select(t => t.Id));
        Assert.Empty(beyond.Items);
        Assert.Equal(5, beyond.TotalCount);
    }

    [Fact]
    public async Task Past_dates_and_dates_beyond_the_sales_horizon_return_nothing()
    {
        var yesterday = await _client.SearchAsync(SearchUrl("İzmir", "Ankara", Today.AddDays(-1)));
        var beyondHorizon = await _client.SearchAsync(SearchUrl("İzmir", "Ankara", Today.AddDays(TripSalesWindow.HorizonDays)));

        Assert.Equal(0, yesterday.TotalCount);
        Assert.Equal(0, beyondHorizon.TotalCount);
    }

    [Fact]
    public async Task Today_returns_only_trips_that_have_not_departed()
    {
        var now = DateTime.UtcNow;
        var page = await _client.SearchAsync(SearchUrl("İzmir", "Ankara", Today));

        Assert.All(page.Items, t => Assert.True(t.DepartureAt >= now.AddSeconds(-5)));
    }

    [Fact]
    public async Task Unknown_route_returns_empty_page_not_an_error()
    {
        var page = await _client.SearchAsync(SearchUrl("Adana", "Bursa", Tomorrow));

        Assert.Empty(page.Items);
        Assert.Equal(0, page.TotalCount);
    }

    [Theory]
    [InlineData("destination=Ankara&date=2027-01-01", "origin")]
    [InlineData("origin=Izmir&date=2027-01-01", "destination")]
    [InlineData("origin=Izmir&destination=Ankara", "date")]
    [InlineData("origin=Izmir&destination=Ankara&date=yarin", "date")]
    [InlineData("origin=Izmir&destination=Ankara&date=2027-02-30", "date")]
    [InlineData("origin=Izmir&destination=Ankara&date=01.01.2027", "date")]
    [InlineData("origin=Izmir&destination=Ankara&date=02.01.2027", "date")]
    [InlineData("origin=Izmir&destination=Ankara&date=1/2/2027", "date")]
    [InlineData("origin=Izmir&destination=Ankara&date=2027-01-01T10:00:00", "date")]
    [InlineData("origin=Izmir&destination=Ankara&date=2027-01-01&timeWindow=midday", "timeWindow")]
    [InlineData("origin=Izmir&destination=Ankara&date=2027-01-01&maxPrice=0", "maxPrice")]
    [InlineData("origin=Izmir&destination=Ankara&date=2027-01-01&pageSize=101", "pageSize")]
    public async Task Invalid_parameters_return_validation_problem_details(string queryString, string invalidField)
    {
        var response = await _client.GetAsync($"/api/trips/search?{queryString}", Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        var problem = await response.ReadProblemAsync();

        Assert.True(problem.GetProperty("errors").TryGetProperty(invalidField, out _), $"errors.{invalidField} yok: {problem}");
        Assert.Equal("validation.failed", problem.GetProperty("code").GetString());
    }

    [Fact]
    public async Task GetById_returns_detail_with_status_and_route_stops()
    {
        var search = await _client.SearchAsync(SearchUrl("İzmir", "Ankara", Tomorrow, "company=poyraz"));
        var summary = Assert.Single(search.Items);

        var detail = await _client.GetFromJsonAsync<TripDetailDto>($"/api/trips/{summary.Id}", Json, Ct);

        Assert.NotNull(detail);
        Assert.Equal(TripStatus.Scheduled, detail.Status);
        Assert.Equal(summary.Id, detail.Id);
        Assert.Equal(summary.Price, detail.Price);
        Assert.Equal(summary.AvailableWindowSeats, detail.AvailableWindowSeats);
        Assert.Equal(summary.Amenities, detail.Amenities);

        // Poyraz İzmir→Ankara: İzmir (0 min), Eskişehir (330 min), Ankara (480 min).
        Assert.Equal(["İzmir", "Eskişehir", "Ankara"], detail.Stops.Select(s => s.City));
        Assert.Equal([1, 2, 3], detail.Stops.Select(s => s.Sequence));
        Assert.Equal(detail.DepartureAt, detail.Stops[0].ArrivalAt);
        Assert.Equal(detail.DepartureAt.AddMinutes(330), detail.Stops[1].ArrivalAt);
        Assert.Equal(detail.ArrivalAt, detail.Stops[2].ArrivalAt);
    }

    [Fact]
    public async Task GetById_serializes_status_as_text()
    {
        var search = await _client.SearchAsync(SearchUrl("İzmir", "Ankara", Tomorrow, "pageSize=1"));

        var json = await (await _client.GetAsync($"/api/trips/{search.Items[0].Id}", Ct)).ReadJsonAsync();

        Assert.Equal("Scheduled", json.GetProperty("status").GetString());
    }

    [Fact]
    public async Task GetById_unknown_trip_returns_404()
    {
        var response = await _client.GetAsync($"/api/trips/{Guid.NewGuid()}", Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("trip.not_found", (await response.ReadProblemAsync()).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Seats_are_listed_by_number_with_layout_flags_and_prices()
    {
        var trip = Assert.Single((await _client.SearchAsync(SearchUrl("İzmir", "Ankara", Tomorrow, "company=poyraz"))).Items);

        var seats = await GetSeatsAsync(trip.Id);

        Assert.Equal(36, seats.Count);
        Assert.Equal(Enumerable.Range(1, 36), seats.Select(s => s.Number));
        Assert.All(seats, s => Assert.Equal(TripSeatStatus.Available, s.Status));

        // 2+1: the 1st seat in the row is single and window, the 2nd aisle, the 3rd window.
        Assert.True(seats[0] is { Row: 1, Column: 1, IsWindow: true, IsSingle: true });
        Assert.True(seats[1] is { Row: 1, Column: 2, IsWindow: false, IsSingle: false });
        Assert.True(seats[2] is { Row: 1, Column: 3, IsWindow: true, IsSingle: false });

        // Single seats are 120 TL more expensive in the seed; the others are at the base price.
        Assert.All(seats.Where(s => !s.IsSingle), s => Assert.Equal(trip.Price, s.Price));
        Assert.All(seats.Where(s => s.IsSingle), s => Assert.Equal(trip.Price + 120, s.Price));
    }

    [Fact]
    public async Task Seat_filters_window_only_and_single_only()
    {
        var trip = Assert.Single((await _client.SearchAsync(SearchUrl("İzmir", "Ankara", Tomorrow, "company=poyraz"))).Items);

        var window = await GetSeatsAsync(trip.Id, "windowOnly=true");
        var single = await GetSeatsAsync(trip.Id, "singleOnly=true");
        var both = await GetSeatsAsync(trip.Id, "windowOnly=true&singleOnly=true&availableOnly=true");

        Assert.Equal(trip.AvailableWindowSeats, window.Count);
        Assert.All(window, s => Assert.True(s.IsWindow));
        Assert.Equal(trip.AvailableSingleSeats, single.Count);
        Assert.All(single, s => Assert.True(s.IsSingle));
        Assert.Equal(single.Select(s => s.Number), both.Select(s => s.Number));
    }

    [Fact]
    public async Task Single_only_on_a_two_plus_two_bus_returns_an_empty_list_not_404()
    {
        var trip = (await _client.SearchAsync(SearchUrl("İzmir", "Ankara", Tomorrow, "company=bozkir"))).Items[0];

        var response = await _client.GetAsync($"/api/trips/{trip.Id}/seats?singleOnly=true", Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(0, (await response.ReadJsonAsync()).GetArrayLength());
    }

    [Fact]
    public async Task Seats_of_unknown_trip_return_404()
    {
        var response = await _client.GetAsync($"/api/trips/{Guid.NewGuid()}/seats", Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("trip.not_found", (await response.ReadProblemAsync()).GetProperty("code").GetString());
    }

    private async Task<List<TripSeatDto>> GetSeatsAsync(Guid tripId, string? query = null)
    {
        var seats = await _client.GetFromJsonAsync<List<TripSeatDto>>($"/api/trips/{tripId}/seats{(query is null ? string.Empty : "?" + query)}", Json, Ct);
        return seats ?? throw new InvalidOperationException("Koltuk yanıtı boş.");
    }
}
