using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TripWise.Infrastructure.Persistence;
using TripWise.IntegrationTests.Infrastructure;
using static TripWise.IntegrationTests.Trips.CatalogTestSupport;

namespace TripWise.IntegrationTests.Trips;

/// <summary>
/// Proof of query quality: the search endpoint runs the same number of SQL commands no matter how many trips it returns.
/// With N+1 (a seat-count or amenity query per trip) the command count would grow with the page size.
/// </summary>
[Collection(IntegrationTestGroup.Name)]
public sealed class TripSearchQueryCountTests : IDisposable
{
    /// <summary>Total count + page + seat counts + amenities.</summary>
    private const int SearchCommandCount = 4;

    private readonly SqlCommandCounter _counter = new();
    private readonly WebApplicationFactory<Program> _factory;
    private readonly HttpClient _client;

    public TripSearchQueryCountTests(TripWiseApiFactory factory)
    {
        // Same application, same database; the only difference is the counter interceptor added to the DbContext.
        // ConfigureDbContext (EF Core 9+) writes extra settings on top of those given with AddDbContext;
        // so the interceptor can be plugged in from the test without touching PersistenceInstaller.
        _factory = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.ConfigureDbContext<TripWiseDbContext>(options => options.AddInterceptors(_counter))));
        _client = _factory.CreateClient();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        _client.Dispose();
        _factory.Dispose();
    }

    [Fact]
    public async Task Search_executes_a_fixed_number_of_sql_commands()
    {
        var url = SearchUrl("İzmir", "Ankara", Tomorrow);
        await _client.SearchAsync(url); // warm-up: the model is compiled on the first request; keep it out of the count

        using (_counter.Record())
        {
            var page = await _client.SearchAsync(url);
            Assert.Equal(5, page.Items.Count);
        }

        var commands = _counter.Commands;

        Assert.Equal(SearchCommandCount, commands.Count);
        Assert.All(commands, sql => Assert.StartsWith("SELECT", sql.TrimStart(), StringComparison.OrdinalIgnoreCase));

        // What the commands are is fixed too: count, page (OFFSET/FETCH), seat counts (GROUP BY), amenities.
        Assert.Contains("COUNT(*)", commands[0], StringComparison.Ordinal);
        Assert.Contains("OFFSET", commands[1], StringComparison.Ordinal);
        Assert.Contains("FETCH NEXT", commands[1], StringComparison.Ordinal);
        Assert.Contains("GROUP BY", commands[2], StringComparison.Ordinal);
        Assert.Contains("[TripSeats]", commands[2], StringComparison.Ordinal);
        Assert.Contains("[Amenities]", commands[3], StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(5)]
    [InlineData(100)]
    public async Task Command_count_does_not_grow_with_page_size(int pageSize)
    {
        var url = SearchUrl("İzmir", "Ankara", Tomorrow, $"pageSize={pageSize}");
        await _client.SearchAsync(url);

        int returned;

        using (_counter.Record())
        {
            returned = (await _client.SearchAsync(url)).Items.Count;
        }

        Assert.Equal(Math.Min(pageSize, 5), returned);
        Assert.Equal(SearchCommandCount, _counter.Commands.Count);
    }

    [Fact]
    public async Task Search_does_not_select_whole_entities()
    {
        var url = SearchUrl("İzmir", "Ankara", Tomorrow);
        await _client.SearchAsync(url);

        using (_counter.Record())
        {
            await _client.SearchAsync(url);
        }

        // Proof of projection: the search never fetches the columns it does not use (CreatedAt, HeldByUserId, RowVersion).
        Assert.All(_counter.Commands, sql =>
        {
            Assert.DoesNotContain("[CreatedAt]", sql, StringComparison.Ordinal);
            Assert.DoesNotContain("[HeldByUserId]", sql, StringComparison.Ordinal);
            Assert.DoesNotContain("[RowVersion]", sql, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task Empty_result_stops_after_the_count_query()
    {
        var url = SearchUrl("Adana", "Bursa", Tomorrow);
        await _client.SearchAsync(url);

        using (_counter.Record())
        {
            await _client.SearchAsync(url);
        }

        Assert.Single(_counter.Commands);
    }

    [Fact]
    public async Task Out_of_range_date_does_not_touch_the_database()
    {
        using (_counter.Record())
        {
            await _client.SearchAsync(SearchUrl("İzmir", "Ankara", Today.AddDays(-1)));
        }

        Assert.Empty(_counter.Commands);
    }

    [Fact]
    public async Task Trip_detail_and_seat_list_use_fixed_command_counts()
    {
        var trip = (await _client.SearchAsync(SearchUrl("İzmir", "Ankara", Tomorrow))).Items[0];
        await _client.GetAsync($"/api/trips/{trip.Id}", Ct);
        await _client.GetAsync($"/api/trips/{trip.Id}/seats", Ct);

        using (_counter.Record())
        {
            (await _client.GetAsync($"/api/trips/{trip.Id}", Ct)).EnsureSuccessStatusCode();
        }

        // Trip row + seat counts + amenities + stops.
        Assert.Equal(4, _counter.Commands.Count);

        using (_counter.Record())
        {
            (await _client.GetAsync($"/api/trips/{trip.Id}/seats", Ct)).EnsureSuccessStatusCode();
        }

        // 48 seats in a single query (TripSeats ⨝ Seats); no query per seat.
        Assert.Single(_counter.Commands);
    }
}
