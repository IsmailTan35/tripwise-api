using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using TripWise.Application.Common.Paging;
using TripWise.Application.Common.Security;
using TripWise.Application.Features.Buses;
using TripWise.Application.Features.Routes;
using TripWise.Application.Features.Trips;
using TripWise.Domain.Trips;
using TripWise.Infrastructure.Persistence;
using TripWise.IntegrationTests.Infrastructure;
using TripWise.IntegrationTests.Trips;
using static TripWise.IntegrationTests.Trips.CatalogTestSupport;

namespace TripWise.IntegrationTests.Admin;

/// <summary>
/// Sefer yönetimi: koltukların toplu üretimi, otobüs çakışması (paralel isteklerle), güncelleme ve RowVersion
/// çakışması, silme/iptal kuralı, ve yönetimden eklenen seferin herkese açık aramadaki görünümü.
/// </summary>
[Collection(IntegrationTestGroup.Name)]
public sealed class AdminTripTests(TripWiseApiFactory factory) : AdminTestBase(factory)
{
    private Guid _routeId;
    private BusDto _bus = null!;

    /// <summary>Poyraz için Adana→Bursa güzergâhı (600 dk) ve 2+1, 10 sıralı (30 koltuk) bir otobüs.</summary>
    private async Task ArrangeAsync()
    {
        _routeId = (await CreateRouteAsync(Admin, PoyrazId)).Route.Id;
        _bus = await CreateBusAsync(Admin, PoyrazId, "34 PYZ 950", "2+1", rows: 10);
    }

    [Fact]
    public async Task Creating_a_trip_generates_a_trip_seat_for_every_bus_seat()
    {
        await ArrangeAsync();
        var departure = Departure(2, 9);

        var trip = await CreateTripAsync(PoyrazAdmin, _routeId, _bus.Id, departure, basePrice: 400, singleSeatSurcharge: 80);

        Assert.Equal(departure, trip.DepartureAt);
        Assert.Equal(departure.AddMinutes(600), trip.ArrivalAt);
        Assert.Equal(TripStatus.Scheduled, trip.Status);
        Assert.Equal(30, trip.TotalSeats);
        Assert.Equal(0, trip.SoldSeats);
        Assert.Equal("ADA-BRS", trip.RouteCode);
        Assert.Equal("34 PYZ 950", trip.PlateNumber);

        var seats = await QueryDbAsync(db => db.TripSeats.AsNoTracking().Where(s => s.TripId == trip.Id).Select(s => new { s.Seat!.IsSingle, s.Price, s.Status }).ToListAsync(Ct));

        Assert.Equal(30, seats.Count);
        Assert.All(seats, s => Assert.Equal(TripSeatStatus.Available, s.Status));
        Assert.All(seats.Where(s => s.IsSingle), s => Assert.Equal(480, s.Price));
        Assert.All(seats.Where(s => !s.IsSingle), s => Assert.Equal(400, s.Price));
    }

    [Fact]
    public async Task Trip_seats_are_inserted_in_batches_not_one_round_trip_per_seat()
    {
        await ArrangeAsync();
        var counter = new SqlCommandCounter();

        using var countingFactory = Factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.ConfigureDbContext<TripWiseDbContext>(options => options.AddInterceptors(counter))));
        using var client = countingFactory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Factory.Jwt.Create(Guid.NewGuid(), [Roles.Admin]));

        using (counter.Record())
        {
            (await PostTripAsync(client, _routeId, _bus.Id, Departure(2, 9))).EnsureSuccessStatusCode();
        }

        // 1 sefer + 30 koltuk = 31 INSERT; satır başına bir gidiş-dönüş olsaydı 31+ komut görülürdü.
        // Beklenen: güzergâh, otobüs+koltuklar, kilit, çakışma denetimi, toplu INSERT, yanıt için okuma.
        var commands = counter.Commands;
        Assert.InRange(commands.Count, 1, 10);
        Assert.Equal(30, await QueryDbAsync(db => db.TripSeats.CountAsync(s => db.Trips.Any(t => t.Id == s.TripId && t.RouteId == _routeId), Ct)));
    }

    [Fact]
    public async Task Same_bus_cannot_be_assigned_to_overlapping_trips()
    {
        await ArrangeAsync();
        var otherBus = await CreateBusAsync(Admin, PoyrazId, "34 PYZ 951");
        var first = await CreateTripAsync(Admin, _routeId, _bus.Id, Departure(2, 9)); // 09:00 - 19:00

        var inside = await PostTripAsync(Admin, _routeId, _bus.Id, Departure(2, 12));
        var straddlingStart = await PostTripAsync(Admin, _routeId, _bus.Id, Departure(2, 3)); // 03:00 - 13:00
        var sameDeparture = await PostTripAsync(Admin, _routeId, _bus.Id, Departure(2, 9));

        Assert.All(new[] { inside, straddlingStart, sameDeparture }, r => Assert.Equal(HttpStatusCode.Conflict, r.StatusCode));
        Assert.Equal("trip.bus_overlap", await ProblemCodeAsync(inside));

        // Tam varış anında başlayan sefer çakışmaz ([kalkış, varış) yarı açık aralık); başka otobüs de serbesttir.
        await CreateTripAsync(Admin, _routeId, _bus.Id, first.ArrivalAt);
        await CreateTripAsync(Admin, _routeId, otherBus.Id, Departure(2, 12));

        // İptal edilen sefer otobüsü serbest bırakır.
        (await Admin.PostAsync($"/api/admin/trips/{first.Id}/cancel", null, Ct)).EnsureSuccessStatusCode();
        await CreateTripAsync(Admin, _routeId, _bus.Id, Departure(2, 8));
    }

    [Fact]
    public async Task Parallel_requests_for_overlapping_trips_on_one_bus_yield_exactly_one_trip()
    {
        await ArrangeAsync();

        // 12 istek aynı anda: hepsi aynı otobüs, hepsi birbiriyle çakışan saatler (09:00, 09:05, 09:10...).
        // Kilit olmasaydı birkaçı "çakışma yok" görüp aynı anda INSERT ederdi.
        var responses = await Task.WhenAll(Enumerable.Range(0, 12).Select(i =>
            PostTripAsync(Factory.CreateClientAs(Roles.Admin), _routeId, _bus.Id, Departure(2, 9, i * 5))));

        Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.Created));
        Assert.Equal(11, responses.Count(r => r.StatusCode == HttpStatusCode.Conflict));
        Assert.Equal(1, await QueryDbAsync(db => db.Trips.CountAsync(t => t.BusId == _bus.Id, Ct)));
        Assert.Equal(30, await QueryDbAsync(db => db.TripSeats.CountAsync(s => db.Trips.Any(t => t.Id == s.TripId && t.BusId == _bus.Id), Ct)));
    }

    [Fact]
    public async Task Trip_create_enforces_business_rules()
    {
        await ArrangeAsync();
        var bozkirBus = (await Admin.GetFromJsonAsync<PagedResult<BusDto>>($"/api/admin/buses?companyId={BozkirId}", Json, Ct))!.Items[0];

        var otherCompanyBus = await PostTripAsync(Admin, _routeId, bozkirBus.Id, Departure(2, 9));
        var inPast = await PostTripAsync(Admin, _routeId, _bus.Id, DateTime.UtcNow.AddMinutes(-5));
        var unknownRoute = await PostTripAsync(Admin, Guid.NewGuid(), _bus.Id, Departure(2, 9));
        var zeroPrice = await PostTripAsync(Admin, _routeId, _bus.Id, Departure(2, 9), basePrice: 0);
        var noTimeZone = await Admin.PostAsJsonAsync("/api/admin/trips", new { routeId = _routeId, busId = _bus.Id, departureAt = "2030-01-01T10:00:00", basePrice = 400 }, Ct);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, otherCompanyBus.StatusCode);
        Assert.Equal("trip_company_mismatch", await ProblemCodeAsync(otherCompanyBus));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, inPast.StatusCode);
        Assert.Equal("trip.departure_in_past", await ProblemCodeAsync(inPast));
        Assert.Equal(HttpStatusCode.NotFound, unknownRoute.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, zeroPrice.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, noTimeZone.StatusCode);

        // Pasif otobüse sefer planlanamaz.
        (await Admin.PutAsJsonAsync($"/api/admin/buses/{_bus.Id}", new { plateNumber = _bus.PlateNumber, model = _bus.Model, isActive = false, rowVersion = _bus.RowVersion }, Ct)).EnsureSuccessStatusCode();
        var inactiveBus = await PostTripAsync(Admin, _routeId, _bus.Id, Departure(2, 9));
        Assert.Equal("trip.inactive_route_or_bus", await ProblemCodeAsync(inactiveBus));

        Assert.Equal(0, await QueryDbAsync(db => db.Trips.CountAsync(t => t.RouteId == _routeId, Ct)));
    }

    [Fact]
    public async Task Departure_with_offset_is_stored_as_utc()
    {
        await ArrangeAsync();
        var local = TurkeyLocalIso(Today.AddDays(2), "20:30");

        var response = await Admin.PostAsJsonAsync("/api/admin/trips", new { routeId = _routeId, busId = _bus.Id, departureAt = local, basePrice = 400 }, Ct);
        var trip = (await response.Content.ReadFromJsonAsync<AdminTripDto>(Json, Ct))!;

        Assert.Equal(Departure(2, 20, 30), trip.DepartureAt);
        Assert.Equal(DateTimeKind.Utc, trip.DepartureAt.Kind);
    }

    [Fact]
    public async Task Update_reschedules_and_reprices_unsold_seats()
    {
        await ArrangeAsync();
        var trip = await CreateTripAsync(Admin, _routeId, _bus.Id, Departure(2, 9), basePrice: 400, singleSeatSurcharge: 80);
        await SetSeatStatusAsync(trip.Id, seatNumber: 2, TripSeatStatus.Sold);

        var response = await PoyrazAdmin.PutAsJsonAsync($"/api/admin/trips/{trip.Id}", new { departureAt = Departure(3, 14), basePrice = 450, rowVersion = trip.RowVersion }, Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var updated = (await response.Content.ReadFromJsonAsync<AdminTripDto>(Json, Ct))!;
        Assert.Equal(Departure(3, 14), updated.DepartureAt);
        Assert.Equal(Departure(3, 14).AddMinutes(600), updated.ArrivalAt);
        Assert.Equal(450, updated.BasePrice);
        Assert.Equal(1, updated.SoldSeats);

        var prices = await QueryDbAsync(db => db.TripSeats.AsNoTracking().Where(s => s.TripId == trip.Id).Select(s => new { s.Seat!.Number, s.Seat.IsSingle, s.Price }).ToListAsync(Ct));

        // Satılmış 2 numara eski fiyatında kalır; diğerleri 50 TL artar, tekli farkı (80) korunur.
        Assert.Equal(400, prices.Single(p => p.Number == 2).Price);
        Assert.All(prices.Where(p => p.Number != 2 && !p.IsSingle), p => Assert.Equal(450, p.Price));
        Assert.All(prices.Where(p => p.IsSingle), p => Assert.Equal(530, p.Price));
    }

    [Fact]
    public async Task Update_cannot_move_a_trip_onto_another_trip_of_the_same_bus_or_edit_a_cancelled_trip()
    {
        await ArrangeAsync();
        var morning = await CreateTripAsync(Admin, _routeId, _bus.Id, Departure(2, 6)); // 06:00 - 16:00
        var evening = await CreateTripAsync(Admin, _routeId, _bus.Id, Departure(2, 18)); // 18:00 - 04:00

        var overlap = await Admin.PutAsJsonAsync($"/api/admin/trips/{evening.Id}", new { departureAt = Departure(2, 12), basePrice = 400, rowVersion = evening.RowVersion }, Ct);
        var ownSlot = await Admin.PutAsJsonAsync($"/api/admin/trips/{evening.Id}", new { departureAt = Departure(2, 19), basePrice = 400, rowVersion = evening.RowVersion }, Ct);

        Assert.Equal(HttpStatusCode.Conflict, overlap.StatusCode);
        Assert.Equal("trip.bus_overlap", await ProblemCodeAsync(overlap));
        Assert.Equal(HttpStatusCode.OK, ownSlot.StatusCode); // kendi eski aralığıyla çakışma sayılmaz

        (await Admin.PostAsync($"/api/admin/trips/{morning.Id}/cancel", null, Ct)).EnsureSuccessStatusCode();
        var cancelledEdit = await Admin.PutAsJsonAsync($"/api/admin/trips/{morning.Id}", new { departureAt = Departure(2, 7), basePrice = 400, rowVersion = morning.RowVersion }, Ct);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, cancelledEdit.StatusCode);
        Assert.Equal("trip.not_editable", await ProblemCodeAsync(cancelledEdit));
    }

    [Fact]
    public async Task Update_that_races_with_a_seat_change_returns_409_and_changes_nothing()
    {
        await ArrangeAsync();
        var trip = await CreateTripAsync(Admin, _routeId, _bus.Id, Departure(2, 9), basePrice: 400);

        // Yarışı belirlenimli kurmak için: güncelleme koltukları okuduktan SONRA, kaydetmeden hemen ÖNCE başka bir
        // bağlantı bir koltuğu satılmış yapar (bir yolcunun o anda satın alması). Koltuk satırının RowVersion'ı
        // değiştiği için güncellemenin UPDATE'i 0 satır etkiler → DbUpdateConcurrencyException → 409.
        var race = new RunOnceBeforeSave(() => SetSeatStatusAsync(trip.Id, seatNumber: 5, TripSeatStatus.Sold));

        using var racingFactory = Factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.ConfigureDbContext<TripWiseDbContext>(options => options.AddInterceptors(race))));
        using var client = racingFactory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Factory.Jwt.Create(Guid.NewGuid(), [Roles.Admin]));

        // İstemciyi oluşturmak uygulamayı başlatır (seed de SaveChanges çağırır); kanca ancak şimdi kurulur.
        race.Arm();
        var response = await client.PutAsJsonAsync($"/api/admin/trips/{trip.Id}", new { departureAt = Departure(3, 9), basePrice = 500, rowVersion = trip.RowVersion }, Ct);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("concurrency.conflict", await ProblemCodeAsync(response));

        // Transaction geri alındı: ne kalkış ne fiyat değişti; yolcunun satın alması duruyor.
        var after = await Admin.GetFromJsonAsync<AdminTripDto>($"/api/admin/trips/{trip.Id}", Json, Ct);
        Assert.Equal(trip.DepartureAt, after!.DepartureAt);
        Assert.Equal(400, after.BasePrice);
        Assert.Equal(1, after.SoldSeats);
        Assert.Equal(30, await QueryDbAsync(db => db.TripSeats.CountAsync(s => s.TripId == trip.Id && s.Price == 400, Ct)));

        // Yeniden denenince başarılı olur. Seferin kendi satırı geri alındığı için sürümü değişmedi.
        Assert.Equal(trip.RowVersion, after.RowVersion);
        var retry = await Admin.PutAsJsonAsync($"/api/admin/trips/{trip.Id}", new { departureAt = Departure(3, 9), basePrice = 500, rowVersion = after.RowVersion }, Ct);
        Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
    }

    [Fact]
    public async Task Trip_without_sales_is_deleted_but_trip_with_sold_or_held_seat_must_be_cancelled()
    {
        await ArrangeAsync();
        var unsold = await CreateTripAsync(Admin, _routeId, _bus.Id, Departure(2, 6));
        var sold = await CreateTripAsync(Admin, _routeId, _bus.Id, Departure(3, 6));
        var held = await CreateTripAsync(Admin, _routeId, _bus.Id, Departure(4, 6));
        await SetSeatStatusAsync(sold.Id, seatNumber: 7, TripSeatStatus.Sold);
        await SetSeatStatusAsync(held.Id, seatNumber: 7, TripSeatStatus.Held, DateTime.UtcNow.AddMinutes(10));

        var deleteUnsold = await PoyrazAdmin.DeleteAsync($"/api/admin/trips/{unsold.Id}", Ct);
        var deleteSold = await PoyrazAdmin.DeleteAsync($"/api/admin/trips/{sold.Id}", Ct);
        var deleteHeld = await PoyrazAdmin.DeleteAsync($"/api/admin/trips/{held.Id}", Ct);

        Assert.Equal(HttpStatusCode.NoContent, deleteUnsold.StatusCode);
        Assert.Equal(0, await QueryDbAsync(db => db.TripSeats.CountAsync(s => s.TripId == unsold.Id, Ct)));
        Assert.Equal(HttpStatusCode.NotFound, (await Admin.GetAsync($"/api/admin/trips/{unsold.Id}", Ct)).StatusCode);

        Assert.Equal(HttpStatusCode.Conflict, deleteSold.StatusCode);
        Assert.Equal("trip.has_sold_seats", await ProblemCodeAsync(deleteSold));
        Assert.Equal(HttpStatusCode.Conflict, deleteHeld.StatusCode);

        // Satışı olan sefer iptal edilir: satır ve koltuk kayıtları kalır, durum değişir.
        var cancel = await PoyrazAdmin.PostAsync($"/api/admin/trips/{sold.Id}/cancel", null, Ct);
        var cancelled = (await cancel.Content.ReadFromJsonAsync<AdminTripDto>(Json, Ct))!;

        Assert.Equal(HttpStatusCode.OK, cancel.StatusCode);
        Assert.Equal(TripStatus.Cancelled, cancelled.Status);
        Assert.Equal(1, cancelled.SoldSeats);
        Assert.Equal(30, await QueryDbAsync(db => db.TripSeats.CountAsync(s => s.TripId == sold.Id, Ct)));
    }

    [Fact]
    public async Task Admin_trip_list_filters_by_route_date_and_status()
    {
        await ArrangeAsync();
        var first = await CreateTripAsync(Admin, _routeId, _bus.Id, Departure(2, 6));
        var second = await CreateTripAsync(Admin, _routeId, _bus.Id, Departure(4, 6));
        (await Admin.PostAsync($"/api/admin/trips/{second.Id}/cancel", null, Ct)).EnsureSuccessStatusCode();

        var byRoute = await ListAsync($"routeId={_routeId}");
        var byDay = await ListAsync($"routeId={_routeId}&from={Iso(Today.AddDays(2))}&to={Iso(Today.AddDays(2))}");
        var cancelled = await ListAsync($"routeId={_routeId}&status=Cancelled");
        var byBus = await ListAsync($"busId={_bus.Id}&status=Scheduled");

        Assert.Equal([first.Id, second.Id], byRoute.Items.Select(t => t.Id));
        Assert.Equal(first.Id, Assert.Single(byDay.Items).Id);
        Assert.Equal(second.Id, Assert.Single(cancelled.Items).Id);
        Assert.Equal(first.Id, Assert.Single(byBus.Items).Id);

        var badRange = await Admin.GetAsync($"/api/admin/trips?from={Iso(Today.AddDays(3))}&to={Iso(Today)}", Ct);
        Assert.Equal(HttpStatusCode.BadRequest, badRange.StatusCode);
    }

    [Fact]
    public async Task Trip_created_by_admin_is_searchable_and_night_window_follows_turkey_time()
    {
        await ArrangeAsync();
        var day = Today.AddDays(2);

        // 01:30 Türkiye = bir önceki günün 22:30'u UTC. Sefer, Türkiye takvimine göre "day" gününün gece seferidir.
        var trip = await CreateTripAsync(Admin, _routeId, _bus.Id, Departure(2, 1, 30), basePrice: 380, singleSeatSurcharge: 60);
        var anonymous = Factory.CreateAnonymousClient();

        var night = await anonymous.SearchAsync(SearchUrl("adana", "bursa", day, "timeWindow=night"));
        var morning = await anonymous.SearchAsync(SearchUrl("adana", "bursa", day, "timeWindow=morning"));
        var previousDay = await anonymous.SearchAsync(SearchUrl("adana", "bursa", day.AddDays(-1)));

        var found = Assert.Single(night.Items);
        Assert.Equal(trip.Id, found.Id);
        Assert.Equal("01:30", found.LocalTime());
        Assert.Equal("poyraz", found.Company.Slug);
        Assert.Equal(380, found.Price);
        Assert.Equal(30, found.AvailableSeats);
        Assert.Equal(10, found.AvailableSingleSeats);
        Assert.Empty(morning.Items);
        Assert.Empty(previousDay.Items);

        // Ara durak (Konya) uçtan uca arama sonucu değildir.
        Assert.Empty((await anonymous.SearchAsync(SearchUrl("adana", "konya", day))).Items);
    }

    [Fact]
    public async Task Search_counts_only_seats_that_can_be_bought_now()
    {
        await ArrangeAsync();
        var day = Today.AddDays(2);
        var trip = await CreateTripAsync(Admin, _routeId, _bus.Id, Departure(2, 9));
        var anonymous = Factory.CreateAnonymousClient();

        // 2+1: 1 numara tekli+cam, 2 koridor, 3 cam; 4 numara (2. sıra) tekli+cam.
        await SetSeatStatusAsync(trip.Id, 1, TripSeatStatus.Sold);
        await SetSeatStatusAsync(trip.Id, 2, TripSeatStatus.Held, DateTime.UtcNow.AddMinutes(10));
        await SetSeatStatusAsync(trip.Id, 4, TripSeatStatus.Held, DateTime.UtcNow.AddMinutes(-1)); // süresi dolmuş tutma

        var found = Assert.Single((await anonymous.SearchAsync(SearchUrl("Adana", "Bursa", day))).Items);

        Assert.Equal(30, found.TotalSeats);
        Assert.Equal(28, found.AvailableSeats);        // 1 satıldı, 2 tutuluyor; 4'ün tutması dolduğu için boş sayılır
        Assert.Equal(19, found.AvailableWindowSeats);  // 20 cam kenarından 1 numara gitti
        Assert.Equal(9, found.AvailableSingleSeats);   // 10 tekliden 1 numara gitti

        var seats = (await anonymous.GetFromJsonAsync<List<TripSeatDto>>($"/api/trips/{trip.Id}/seats", Json, Ct))!;
        var available = await anonymous.GetFromJsonAsync<List<TripSeatDto>>($"/api/trips/{trip.Id}/seats?availableOnly=true", Json, Ct);
        var availableWindow = await anonymous.GetFromJsonAsync<List<TripSeatDto>>($"/api/trips/{trip.Id}/seats?availableOnly=true&windowOnly=true", Json, Ct);

        Assert.Equal(TripSeatStatus.Sold, seats.Single(s => s.Number == 1).Status);
        Assert.Equal(TripSeatStatus.Held, seats.Single(s => s.Number == 2).Status);
        Assert.Equal(TripSeatStatus.Available, seats.Single(s => s.Number == 4).Status);
        Assert.Equal(28, available!.Count);
        Assert.DoesNotContain(available, s => s.Number is 1 or 2);
        Assert.Equal(found.AvailableWindowSeats, availableWindow!.Count);

        // İptal edilen sefer aramada görünmez; ayrıntısı durumuyla okunabilir.
        (await Admin.PostAsync($"/api/admin/trips/{trip.Id}/cancel", null, Ct)).EnsureSuccessStatusCode();
        Assert.Empty((await anonymous.SearchAsync(SearchUrl("Adana", "Bursa", day))).Items);
        Assert.Equal(TripStatus.Cancelled, (await anonymous.GetFromJsonAsync<TripDetailDto>($"/api/trips/{trip.Id}", Json, Ct))!.Status);
    }

    private async Task<PagedResult<AdminTripDto>> ListAsync(string query) =>
        (await Admin.GetFromJsonAsync<PagedResult<AdminTripDto>>($"/api/admin/trips?{query}", Json, Ct))!;

    private static string TurkeyLocalIso(DateOnly date, string time) => $"{Iso(date)}T{time}:00+03:00";

    /// <summary>Kurulduktan (Arm) sonraki ilk SaveChanges'ten hemen önce verilen işi bir kez çalıştırır (eşzamanlı bir işlemi taklit eder).</summary>
    private sealed class RunOnceBeforeSave(Func<Task> action) : SaveChangesInterceptor
    {
        private int _armed;

        public void Arm() => Interlocked.Exchange(ref _armed, 1);

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            // Interlocked.Exchange: "değeri değiştir ve eskisini ver" işlemini bölünmez (atomik) yapar; iş bir kez çalışır.
            if (Interlocked.Exchange(ref _armed, 0) == 1)
            {
                await action();
            }

            return await base.SavingChangesAsync(eventData, result, cancellationToken);
        }
    }
}
