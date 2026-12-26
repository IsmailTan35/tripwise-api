using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using StackExchange.Redis;
using TripWise.Application.Features.Reservations;
using TripWise.Domain.Reservations;
using TripWise.Domain.Trips;
using TripWise.Infrastructure.Persistence;
using TripWise.IntegrationTests.Infrastructure;

namespace TripWise.IntegrationTests.Reservations;

/// <summary>
/// Koltuk eşzamanlılığının kanıtı: gerçek SQL Server ve Redis'e karşı paralel istekler. Her senaryo iki kez koşar:
/// Redis ayaktayken (iki katman birlikte) ve Redis'e hiç ulaşılamazken (yalnızca veritabanı katmanı).
/// </summary>
[Collection(IntegrationTestGroup.Name)]
public sealed class SeatHoldConcurrencyTests(TripWiseApiFactory factory) : BookingTestBase(factory)
{
    private const int ParallelUsers = 20;

    private static readonly string[] LosingCodes = ["reservation.seats_busy", "reservation.seats_unavailable"];

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Twenty_parallel_requests_for_the_same_seat_produce_exactly_one_winner(bool redisAvailable)
    {
        await using var host = CreateHost(redisAvailable);
        var tripId = await FindTripAsync();
        var travellers = await NewTravellersAsync(ParallelUsers, host);

        // Hepsi aynı anda aynı koltuğu ister.
        var responses = await InParallelAsync(travellers, t => PostHoldAsync(t.Client, tripId, 7));

        var winners = responses.Where(r => r.Response.StatusCode == HttpStatusCode.Created).ToList();
        var losers = responses.Where(r => r.Response.StatusCode != HttpStatusCode.Created).ToList();

        Assert.Single(winners);
        Assert.Equal(ParallelUsers - 1, losers.Count);

        foreach (var loser in losers)
        {
            Assert.Equal(HttpStatusCode.Conflict, loser.Response.StatusCode);
            Assert.Contains(await ProblemCodeAsync(loser.Response), LosingCodes);
        }

        // Veritabanı: tam bir rezervasyon, tek kalem; koltuk kazananın adına tutuluyor.
        var winner = winners[0];
        var reservation = (await winner.Response.Content.ReadFromJsonAsync<ReservationDto>(Json, Ct))!;
        var seat = (await SeatRowsAsync(tripId))[7];

        Assert.Equal(TripSeatStatus.Held, seat.Status);
        Assert.Equal(winner.Traveller.UserId, seat.HeldByUserId);
        Assert.Equal(reservation.ExpiresAt, seat.HeldUntil);

        var stored = await QueryDbAsync(db => db.Reservations.AsNoTracking().Where(r => r.TripId == tripId).Include(r => r.Items).ToListAsync(Ct));

        Assert.Single(stored);
        Assert.Equal(reservation.Id, stored[0].Id);
        Assert.Single(stored[0].Items);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Overlapping_seat_sets_never_leave_a_partial_hold(bool redisAvailable)
    {
        await using var host = CreateHost(redisAvailable);
        var tripId = await FindTripAsync();

        // Birbirine zincir gibi değen kümeler: her istek en az bir komşusuyla çakışır, hiçbiri bir diğeriyle aynı değil.
        int[][] seatSets =
        [
            [1, 2, 3], [3, 4, 5], [5, 6, 7], [7, 8, 9], [9, 10, 1],
            [2, 4], [4, 6], [6, 8], [8, 10], [10, 2],
            [1, 5, 9], [3, 7], [11, 12], [12, 13, 1], [13, 14, 15, 16, 17],
            [17, 18], [18, 19, 20], [20, 11], [14, 2], [16, 6, 19],
        ];

        var travellers = await NewTravellersAsync(seatSets.Length, host);
        var requests = travellers.Zip(seatSets, (traveller, seats) => (Traveller: traveller, Seats: seats)).ToList();

        var responses = await InParallelAsync(requests, r => PostHoldAsync(r.Traveller.Client, tripId, r.Seats));

        var won = responses.Where(r => r.Response.StatusCode == HttpStatusCode.Created).Select(r => r.Traveller).ToList();

        Assert.NotEmpty(won);
        Assert.All(responses.Where(r => r.Response.StatusCode != HttpStatusCode.Created), r => Assert.Equal(HttpStatusCode.Conflict, r.Response.StatusCode));

        // 1. Kazananların koltuk kümeleri ayrık: hiçbir koltuk iki rezervasyona girmedi.
        var wonSeats = won.SelectMany(w => w.Seats).ToList();
        Assert.Equal(wonSeats.Count, wonSeats.Distinct().Count());

        // 2. Kısmi tutma yok: tutulan koltuklar TAM OLARAK kazananların koltuklarıdır. Kaybeden bir istek, kümesindeki
        //    çakışmayan koltukları tutulu bırakmış olsaydı burada fazladan koltuk görünürdü.
        var seats = await SeatRowsAsync(tripId);
        var held = seats.Values.Where(s => s.Status == TripSeatStatus.Held).Select(s => s.Number).Order().ToList();

        Assert.Equal(wonSeats.Order().ToList(), held);

        // 3. Her tutulan koltuk, onu isteyen kazananın adına.
        foreach (var winner in won)
        {
            Assert.All(winner.Seats, number => Assert.Equal(winner.Traveller.UserId, seats[number].HeldByUserId));
        }

        // 4. Rezervasyon tarafı da aynı şeyi söylüyor: kazanan sayısı kadar taslak, kalem sayısı = tutulan koltuk sayısı.
        var (reservationCount, itemCount) = await QueryDbAsync(async db => (
            await db.Reservations.CountAsync(r => r.TripId == tripId && r.Status == ReservationStatus.Draft, Ct),
            await db.ReservationItems.CountAsync(i => i.TripSeat!.TripId == tripId, Ct)));

        Assert.Equal(won.Count, reservationCount);
        Assert.Equal(held.Count, itemCount);
    }

    [Fact]
    public async Task Database_layer_alone_rejects_a_hold_based_on_a_stale_seat_version()
    {
        // Yarışın yavaş çekimi, Redis ve HTTP olmadan: iki işlem aynı koltuğu okur, ikisi de "boş" görür.
        var tripId = await FindTripAsync();
        var users = await NewTravellersAsync(2);

        await using var firstScope = Factory.Services.CreateAsyncScope();
        await using var secondScope = Factory.Services.CreateAsyncScope();
        var first = firstScope.ServiceProvider.GetRequiredService<TripWiseDbContext>();
        var second = secondScope.ServiceProvider.GetRequiredService<TripWiseDbContext>();

        var seatReadByFirst = await first.TripSeats.SingleAsync(s => s.TripId == tripId && s.Seat!.Number == 3, Ct);
        var seatReadBySecond = await second.TripSeats.SingleAsync(s => s.TripId == tripId && s.Seat!.Number == 3, Ct);
        Assert.Equal(seatReadByFirst.RowVersion, seatReadBySecond.RowVersion);

        var now = DateTime.UtcNow;
        seatReadByFirst.Hold(users[0].UserId, now.AddMinutes(10), now);
        seatReadBySecond.Hold(users[1].UserId, now.AddMinutes(10), now);

        // İlki yazar: UPDATE ... WHERE Id = @id AND RowVersion = @okunan → 1 satır; SQL Server sürümü ilerletir.
        await first.SaveChangesAsync(Ct);

        // İkincinin elindeki sürüm artık eski: 0 satır etkilenir, EF bunu hata olarak bildirir.
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => second.SaveChangesAsync(Ct));

        var seat = (await SeatRowsAsync(tripId))[3];
        Assert.Equal(users[0].UserId, seat.HeldByUserId);
    }

    [Fact]
    public async Task Redis_lock_is_released_after_the_request_so_the_next_hold_is_not_blocked()
    {
        var tripId = await FindTripAsync();
        var traveller = await NewTravellerAsync();

        await HoldAsync(traveller.Client, tripId, 1);

        var redis = Factory.Services.GetRequiredService<IConnectionMultiplexer>();
        var keys = redis.GetServer(redis.GetEndPoints()[0]).Keys(pattern: "tripwise:seat-lock:*").ToList();

        Assert.Empty(keys);
    }

    /// <summary>
    /// Redis'e ulaşılamayan uygulama örneği: aynı SQL Server'a bağlanır, Redis adresi ise kimsenin dinlemediği bir
    /// porttur. Böylece sınanan şey sahte bir kilit değil, gerçekten kopuk bir Redis bağlantısıdır.
    /// </summary>
    private WebApplicationFactory<Program> CreateHost(bool redisAvailable)
    {
        if (redisAvailable)
        {
            return Factory.WithWebHostBuilder(_ => { });
        }

        var host = Factory.WithWebHostBuilder(builder =>
            builder.UseSetting("ConnectionStrings:Redis", "127.0.0.1:1,connectTimeout=250,connectRetry=0,abortConnect=false"));

        Assert.False(host.Services.GetRequiredService<IConnectionMultiplexer>().IsConnected);
        return host;
    }

    /// <summary>Tüm istekleri aynı anda başlatır (her biri kendi iş parçacığında) ve yanıtları toplar.</summary>
    private static async Task<List<(T Traveller, HttpResponseMessage Response)>> InParallelAsync<T>(
        IReadOnlyList<T> items,
        Func<T, Task<HttpResponseMessage>> send)
    {
        // Başlama işareti: görevler hazır bekler, işaret verilince hepsi birden yola çıkar.
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var tasks = items.Select(item => Task.Run(async () =>
        {
            await start.Task;
            return (item, await send(item));
        })).ToList();

        start.SetResult();
        return [.. await Task.WhenAll(tasks)];
    }
}
