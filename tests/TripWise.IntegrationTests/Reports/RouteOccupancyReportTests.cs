using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TripWise.Application.Common.Security;
using TripWise.Application.Common.Time;
using TripWise.Application.Features.Reports;
using TripWise.Domain.Trips;
using TripWise.Infrastructure.Persistence;
using TripWise.IntegrationTests.Infrastructure;
using static TripWise.IntegrationTests.Trips.CatalogTestSupport;

namespace TripWise.IntegrationTests.Reports;

/// <summary>
/// <c>GET /api/reports/route-occupancy</c>: the result comes from the <c>usp_GetRouteOccupancyReport</c> stored procedure.
/// Proof of correctness: the same data is loaded into memory with EF Core, computed with LINQ and compared row by row.
/// </summary>
[Collection(IntegrationTestGroup.Name)]
public sealed class RouteOccupancyReportTests(TripWiseApiFactory factory) : IAsyncLifetime
{
    private Guid _poyrazId;
    private Guid _cancelledTripId;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static DateOnly From => Today;

    private static DateOnly To => Today.AddDays(TripWiseApiFactory.SeedDays - 1);

    public async ValueTask InitializeAsync()
    {
        await factory.ResetDatabaseAsync();

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TripWiseDbContext>();
        _poyrazId = await db.Companies.Where(c => c.Slug == "poyraz").Select(c => c.Id).SingleAsync(Ct);

        // The seed has no sales; to make the report meaningful, a number of seats that varies from trip to trip is marked as sold:
        // every 3rd seat on cheap trips, the first 5 seats on expensive ones, none on some.
        await db.TripSeats
            .Where(s => s.Seat!.Number % 3 == 0 && db.Trips.Any(t => t.Id == s.TripId && t.BasePrice < 480))
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, TripSeatStatus.Sold), Ct);
        await db.TripSeats
            .Where(s => s.Seat!.Number <= 5 && db.Trips.Any(t => t.Id == s.TripId && t.BasePrice >= 650))
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, TripSeatStatus.Sold), Ct);

        // A held seat is not a sale; a cancelled trip is not included in the report (even if it has sold seats).
        await db.TripSeats
            .Where(s => s.Seat!.Number == 1 && s.Status == TripSeatStatus.Available)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, TripSeatStatus.Held).SetProperty(x => x.HeldUntil, DateTime.UtcNow.AddMinutes(10)), Ct);

        _cancelledTripId = await db.Trips
            .Where(t => t.BasePrice < 480 && t.Seats.Any(s => s.Status == TripSeatStatus.Sold))
            .OrderBy(t => t.DepartureAt)
            .Select(t => t.Id)
            .FirstAsync(Ct);
        await db.Trips.Where(t => t.Id == _cancelledTripId).ExecuteUpdateAsync(t => t.SetProperty(x => x.Status, TripStatus.Cancelled), Ct);
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task Stored_procedure_result_matches_the_same_report_computed_with_linq()
    {
        var actual = await GetAsync(factory.CreateClientAs(Roles.Admin), From, To);
        var expected = await ComputeWithLinqAsync(From, To, companyId: null);

        Assert.Equal(20, expected.Count); // all 20 routes have trips
        Assert.Equal(expected.Count, actual.Count);

        // record: two rows are equal if all their fields are equal; the order (company name, route code) must be the same too.
        Assert.Equal(expected, actual);

        // Make sure the setup really produced discriminating data: the rates are not all the same.
        Assert.Contains(actual, r => r.SoldSeats > 0);
        Assert.Contains(actual, r => r.SoldSeats == 0);
        Assert.True(actual.Select(r => r.OccupancyRate).Distinct().Count() >= 3);
        Assert.All(actual, r => Assert.InRange(r.OccupancyRate, 0m, 1m));
    }

    [Fact]
    public async Task Totals_match_raw_table_counts_and_cancelled_trips_are_excluded()
    {
        var rows = await GetAsync(factory.CreateClientAs(Roles.Admin), From, To);

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TripWiseDbContext>();
        var activeTrips = db.Trips.Where(t => t.Status != TripStatus.Cancelled);
        var cancelledSold = await db.TripSeats.CountAsync(s => s.TripId == _cancelledTripId && s.Status == TripSeatStatus.Sold, Ct);

        Assert.True(cancelledSold > 0);
        Assert.Equal(await activeTrips.CountAsync(Ct), rows.Sum(r => r.TripCount));
        Assert.Equal(await db.TripSeats.CountAsync(s => activeTrips.Any(t => t.Id == s.TripId), Ct), rows.Sum(r => r.TotalSeats));
        Assert.Equal(
            await db.TripSeats.CountAsync(s => s.Status == TripSeatStatus.Sold && activeTrips.Any(t => t.Id == s.TripId), Ct),
            rows.Sum(r => r.SoldSeats));
        Assert.Equal(
            await db.TripSeats.Where(s => s.Status == TripSeatStatus.Sold && activeTrips.Any(t => t.Id == s.TripId)).SumAsync(s => s.Price, Ct),
            rows.Sum(r => r.Revenue));
    }

    [Fact]
    public async Task Date_range_is_inclusive_and_uses_turkey_calendar_days()
    {
        var tomorrow = Today.AddDays(1);

        var oneDay = await GetAsync(factory.CreateClientAs(Roles.Admin), tomorrow, tomorrow);
        var expected = await ComputeWithLinqAsync(tomorrow, tomorrow, companyId: null);

        Assert.Equal(expected, oneDay);

        // The seed timetable has 30 trips a day; one may have been cancelled (the cancelled one is the earliest trip).
        Assert.InRange(oneDay.Sum(r => r.TripCount), 29, 30);
    }

    [Fact]
    public async Task Company_admin_sees_only_their_own_company()
    {
        var client = factory.CreateClientAs(Roles.CompanyAdmin, companyId: _poyrazId);

        var own = await GetAsync(client, From, To);
        var explicitOwn = await GetAsync(client, From, To, _poyrazId);

        Assert.Equal(6, own.Count);
        Assert.All(own, r => Assert.Equal("Poyraz Turizm", r.CompanyName));
        Assert.Equal(await ComputeWithLinqAsync(From, To, _poyrazId), own);
        Assert.Equal(own, explicitOwn);
    }

    [Fact]
    public async Task Company_admin_cannot_request_another_company()
    {
        var bozkirId = await CompanyIdAsync("bozkir");
        var client = factory.CreateClientAs(Roles.CompanyAdmin, companyId: _poyrazId);

        var response = await client.GetAsync($"/api/reports/route-occupancy?from={Iso(From)}&to={Iso(To)}&companyId={bozkirId}", Ct);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("report.forbidden_company", (await response.ReadProblemAsync()).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Admin_can_filter_by_company()
    {
        var bozkirId = await CompanyIdAsync("bozkir");

        var rows = await GetAsync(factory.CreateClientAs(Roles.Admin), From, To, bozkirId);

        Assert.Equal(8, rows.Count);
        Assert.All(rows, r => Assert.Equal(bozkirId, r.CompanyId));
        Assert.Equal(await ComputeWithLinqAsync(From, To, bozkirId), rows);
    }

    [Fact]
    public async Task Report_requires_staff_role_and_valid_dates()
    {
        var url = $"/api/reports/route-occupancy?from={Iso(From)}&to={Iso(To)}";

        var anonymous = await factory.CreateAnonymousClient().GetAsync(url, Ct);
        var passenger = await factory.CreateClientAs(Roles.Passenger).GetAsync(url, Ct);
        var missingDate = await factory.CreateClientAs(Roles.Admin).GetAsync($"/api/reports/route-occupancy?from={Iso(From)}", Ct);
        var reversed = await factory.CreateClientAs(Roles.Admin).GetAsync($"/api/reports/route-occupancy?from={Iso(To)}&to={Iso(From.AddDays(-1))}", Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, passenger.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, missingDate.StatusCode);
        Assert.True((await missingDate.ReadProblemAsync()).GetProperty("errors").TryGetProperty("to", out _));
        Assert.Equal(HttpStatusCode.BadRequest, reversed.StatusCode);
    }

    [Theory]
    [InlineData("from=01.01.2027&to=2027-01-05", "from")]
    [InlineData("from=2027-01-01&to=05.01.2027", "to")]
    [InlineData("from=1/2/2027&to=2027-01-05", "from")]
    [InlineData("from=2027-01-01&to=2027-01-05T00:00:00", "to")]
    public async Task Dates_must_be_iso_calendar_dates(string queryString, string invalidField)
    {
        // Formats with an ambiguous day/month order are rejected instead of silently returning the report for the wrong range.
        var response = await factory.CreateClientAs(Roles.Admin).GetAsync($"/api/reports/route-occupancy?{queryString}", Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        var problem = await response.ReadProblemAsync();
        Assert.True(problem.GetProperty("errors").TryGetProperty(invalidField, out _), $"errors.{invalidField} yok: {problem}");
        Assert.Equal("validation.failed", problem.GetProperty("code").GetString());
    }

    [Fact]
    public async Task Empty_range_returns_an_empty_list()
    {
        var rows = await GetAsync(factory.CreateClientAs(Roles.Admin), Today.AddDays(200), Today.AddDays(201));

        Assert.Empty(rows);
    }

    private static async Task<List<RouteOccupancyRow>> GetAsync(HttpClient client, DateOnly from, DateOnly to, Guid? companyId = null)
    {
        var url = $"/api/reports/route-occupancy?from={Iso(from)}&to={Iso(to)}{(companyId is null ? string.Empty : $"&companyId={companyId}")}";
        var rows = await client.GetFromJsonAsync<List<RouteOccupancyRow>>(url, Json, Ct);
        return rows ?? throw new InvalidOperationException("Rapor yanıtı boş.");
    }

    private async Task<Guid> CompanyIdAsync(string slug)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<TripWiseDbContext>().Companies.Where(c => c.Slug == slug).Select(c => c.Id).SingleAsync(Ct);
    }

    /// <summary>
    /// Independent computation of the report: the raw rows (trip + seat) are loaded with EF, grouping and aggregation are done
    /// in memory with LINQ. The view and procedure are not used; a bug in the T-SQL cannot have been repeated here.
    /// </summary>
    private async Task<List<RouteOccupancyRow>> ComputeWithLinqAsync(DateOnly from, DateOnly to, Guid? companyId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TripWiseDbContext>();
        var fromUtc = TurkeyTime.DayRangeUtc(from).Start;
        var toUtc = TurkeyTime.DayRangeUtc(to).End;

        var trips = await db.Trips
            .AsNoTracking()
            .Where(t => t.DepartureAt >= fromUtc && t.DepartureAt < toUtc && t.Status != TripStatus.Cancelled)
            .Where(t => companyId == null || t.CompanyId == companyId)
            .Select(t => new
            {
                t.Id,
                t.RouteId,
                RouteCode = t.Route!.Code,
                RouteName = t.Route.Name,
                OriginCity = t.Route.OriginStation!.City,
                DestinationCity = t.Route.DestinationStation!.City,
                t.CompanyId,
                CompanyName = t.Company!.Name,
            })
            .ToListAsync(Ct);

        var tripIds = trips.Select(t => t.Id).ToHashSet();
        var seats = (await db.TripSeats.AsNoTracking().Select(s => new { s.TripId, s.Status, s.Price }).ToListAsync(Ct))
            .Where(s => tripIds.Contains(s.TripId))
            .ToLookup(s => s.TripId);

        return [.. trips
            .GroupBy(t => new { t.RouteId, t.RouteCode, t.RouteName, t.OriginCity, t.DestinationCity, t.CompanyId, t.CompanyName })
            .Select(g =>
            {
                var routeSeats = g.SelectMany(t => seats[t.Id]).ToList();
                var sold = routeSeats.Where(s => s.Status == TripSeatStatus.Sold).ToList();

                return new RouteOccupancyRow
                {
                    RouteId = g.Key.RouteId,
                    RouteCode = g.Key.RouteCode,
                    RouteName = g.Key.RouteName,
                    OriginCity = g.Key.OriginCity,
                    DestinationCity = g.Key.DestinationCity,
                    CompanyId = g.Key.CompanyId,
                    CompanyName = g.Key.CompanyName,
                    TripCount = g.Count(),
                    TotalSeats = routeSeats.Count,
                    SoldSeats = sold.Count,
                    OccupancyRate = routeSeats.Count == 0 ? 0 : Math.Round((decimal)sold.Count / routeSeats.Count, 4, MidpointRounding.AwayFromZero),
                    Revenue = sold.Sum(s => s.Price),
                };
            })
            .OrderBy(r => r.CompanyName, StringComparer.Ordinal)
            .ThenBy(r => r.RouteCode, StringComparer.Ordinal)];
    }
}
