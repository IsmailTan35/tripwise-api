using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TripWise.Infrastructure.Persistence;
using TripWise.IntegrationTests.Infrastructure;
using static TripWise.IntegrationTests.Trips.CatalogTestSupport;

namespace TripWise.IntegrationTests.Trips;

/// <summary>
/// Sorgu kalitesinin kanıtı: arama uç noktası kaç sefer dönerse dönsün aynı sayıda SQL komutu çalıştırır.
/// N+1 olsaydı (sefer başına koltuk sayısı ya da olanak sorgusu) komut sayısı sayfa boyutuyla birlikte artardı.
/// </summary>
[Collection(IntegrationTestGroup.Name)]
public sealed class TripSearchQueryCountTests : IDisposable
{
    /// <summary>Toplam sayı + sayfa + koltuk sayıları + olanaklar.</summary>
    private const int SearchCommandCount = 4;

    private readonly SqlCommandCounter _counter = new();
    private readonly WebApplicationFactory<Program> _factory;
    private readonly HttpClient _client;

    public TripSearchQueryCountTests(TripWiseApiFactory factory)
    {
        // Aynı uygulama, aynı veritabanı; tek fark DbContext'e sayaç interceptor'ının eklenmesi.
        // ConfigureDbContext (EF Core 9+), AddDbContext ile verilmiş ayarların üzerine ek ayar yazar;
        // böylece PersistenceInstaller'a dokunmadan testte interceptor takılabilir.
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
        await _client.SearchAsync(url); // ısınma: ilk istekte model derlenir, sayıma karışmasın

        using (_counter.Record())
        {
            var page = await _client.SearchAsync(url);
            Assert.Equal(5, page.Items.Count);
        }

        var commands = _counter.Commands;

        Assert.Equal(SearchCommandCount, commands.Count);
        Assert.All(commands, sql => Assert.StartsWith("SELECT", sql.TrimStart(), StringComparison.OrdinalIgnoreCase));

        // Komutların ne olduğu da sabit: sayı, sayfa (OFFSET/FETCH), koltuk sayıları (GROUP BY), olanaklar.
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

        // İzdüşüm kanıtı: arama, kullanmadığı sütunları (CreatedAt, HeldByUserId, RowVersion) hiç çekmez.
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

        // Sefer satırı + koltuk sayıları + olanaklar + duraklar.
        Assert.Equal(4, _counter.Commands.Count);

        using (_counter.Record())
        {
            (await _client.GetAsync($"/api/trips/{trip.Id}/seats", Ct)).EnsureSuccessStatusCode();
        }

        // 48 koltuk tek sorguda (TripSeats ⨝ Seats); koltuk başına sorgu yok.
        Assert.Single(_counter.Commands);
    }
}
