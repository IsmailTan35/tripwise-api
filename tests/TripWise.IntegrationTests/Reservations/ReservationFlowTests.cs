using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using TripWise.Application.Common.Paging;
using TripWise.Application.Common.Security;
using TripWise.Application.Features.Reservations;
using TripWise.Application.Features.Trips;
using TripWise.Domain.Reservations;
using TripWise.Domain.Trips;
using TripWise.IntegrationTests.Auth;
using TripWise.IntegrationTests.Infrastructure;

namespace TripWise.IntegrationTests.Reservations;

/// <summary>Draft, confirmation, read, authorization and expiration: single-user (race-free) flows and error paths.</summary>
[Collection(IntegrationTestGroup.Name)]
public sealed class ReservationFlowTests(TripWiseApiFactory factory) : BookingTestBase(factory)
{
    [Fact]
    public async Task Hold_creates_a_draft_without_passengers_and_holds_the_seats_for_ten_minutes()
    {
        var tripId = await FindTripAsync();
        var traveller = await NewTravellerAsync();
        var before = DateTime.UtcNow;

        var response = await PostHoldAsync(traveller.Client, tripId, 12, 11);
        var draft = (await response.Content.ReadFromJsonAsync<ReservationDto>(Json, Ct))!;

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.EndsWith($"/api/reservations/{draft.Id}", response.Headers.Location!.ToString(), StringComparison.OrdinalIgnoreCase);

        Assert.Equal(ReservationStatus.Draft, draft.Status);
        Assert.Equal(ReservationSource.Web, draft.Source);
        Assert.Equal(traveller.UserId, draft.UserId);
        Assert.Equal(6, draft.Pnr.Length);
        Assert.Equal(tripId, draft.Trip.Id);
        Assert.Equal("poyraz", draft.Trip.Company.Slug);

        // The items are sorted by seat number; no passenger and no ticket number.
        Assert.Equal([11, 12], draft.Items.Select(i => i.SeatNumber));
        Assert.All(draft.Items, item =>
        {
            Assert.Null(item.Passenger);
            Assert.Null(item.TicketNumber);
        });
        Assert.Equal(draft.Items.Sum(i => i.Price), draft.TotalAmount);

        // 10 minutes.
        Assert.InRange(draft.ExpiresAt!.Value, before.AddMinutes(10).AddSeconds(-1), DateTime.UtcNow.AddMinutes(10).AddSeconds(1));

        // The seat map shows the seats as held; the other passenger cannot take the same seat.
        var seats = (await traveller.Client.GetFromJsonAsync<List<TripSeatDto>>($"/api/trips/{tripId}/seats", Json, Ct))!;
        Assert.All(seats.Where(s => s.Number is 11 or 12), s => Assert.Equal(TripSeatStatus.Held, s.Status));

        var other = await NewTravellerAsync();
        await AssertProblemAsync(await PostHoldAsync(other.Client, tripId, 12, 13), HttpStatusCode.Conflict, "reservation.seats_unavailable");

        // The conflicting request did not hold number 13 either.
        Assert.Equal(TripSeatStatus.Available, (await SeatRowsAsync(tripId))[13].Status);
    }

    [Fact]
    public async Task Hold_enforces_the_business_rules_with_problem_details()
    {
        var tripId = await FindTripAsync();
        var traveller = await NewTravellerAsync();

        // At most 5 seats (policy document): the 6th seat is 422.
        await AssertProblemAsync(await PostHoldAsync(traveller.Client, tripId, 1, 2, 3, 4, 5, 6), HttpStatusCode.UnprocessableEntity, "reservation.too_many_seats");

        // Exactly 5 seats is valid.
        Assert.Equal(5, (await HoldAsync(traveller.Client, tripId, 1, 2, 3, 4, 5)).Items.Count);

        // A seat number that does not exist on the bus.
        await AssertProblemAsync(await PostHoldAsync(traveller.Client, tripId, 999), HttpStatusCode.UnprocessableEntity, "reservation.seat_not_found");

        // Non-existent trip.
        await AssertProblemAsync(await PostHoldAsync(traveller.Client, Guid.NewGuid(), 1), HttpStatusCode.NotFound, "trip.not_found");

        // Format errors are 400 and per field.
        foreach (var seats in new[] { Array.Empty<int>(), [8, 8], [0], [-3] })
        {
            var invalid = await PostHoldAsync(traveller.Client, tripId, seats);
            Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
            Assert.True((await invalid.ReadProblemAsync()).GetProperty("errors").TryGetProperty("seatNumbers", out _));
        }

        // Not signed in.
        Assert.Equal(HttpStatusCode.Unauthorized, (await PostHoldAsync(Factory.CreateAnonymousClient(), tripId, 9)).StatusCode);

        // None of the invalid requests held a seat.
        var held = (await SeatRowsAsync(tripId)).Values.Where(s => s.Status == TripSeatStatus.Held).Select(s => s.Number).Order();
        Assert.Equal([1, 2, 3, 4, 5], held);
    }

    [Fact]
    public async Task Hold_is_refused_for_trips_outside_the_sales_window()
    {
        var traveller = await NewTravellerAsync();

        // A trip that has departed.
        var departed = await FindTripAsync();
        await SetDepartureAsync(departed, hoursFromNow: -1);
        await AssertProblemAsync(await PostHoldAsync(traveller.Client, departed, 1), HttpStatusCode.UnprocessableEntity, "reservation.trip_not_on_sale");

        // Beyond the 30-day sales horizon.
        var farAway = await FindTripAsync("bozkir");
        await SetDepartureAsync(farAway, hoursFromNow: 24 * 32);
        await AssertProblemAsync(await PostHoldAsync(traveller.Client, farAway, 1), HttpStatusCode.UnprocessableEntity, "reservation.trip_not_on_sale");

        // A cancelled trip.
        var cancelled = await FindTripAsync("ege-yildizi");
        await QueryDbAsync(db => db.Trips.Where(t => t.Id == cancelled).ExecuteUpdateAsync(s => s.SetProperty(t => t.Status, TripStatus.Cancelled), Ct));
        await AssertProblemAsync(await PostHoldAsync(traveller.Client, cancelled, 1), HttpStatusCode.UnprocessableEntity, "reservation.trip_not_on_sale");
    }

    [Fact]
    public async Task Confirm_requires_a_passenger_for_every_seat_and_moves_to_pending_payment_without_extending_the_hold()
    {
        var tripId = await FindTripAsync();
        var traveller = await NewTravellerAsync();
        var draft = await HoldAsync(traveller.Client, tripId, 5, 6);

        // Missing passenger, extra passenger, wrong seat: all 422.
        await AssertProblemAsync(await PostConfirmAsync(traveller.Client, draft.Id, 5), HttpStatusCode.UnprocessableEntity, "reservation.passengers_mismatch");
        await AssertProblemAsync(await PostConfirmAsync(traveller.Client, draft.Id, 5, 6, 7), HttpStatusCode.UnprocessableEntity, "reservation.passengers_mismatch");
        await AssertProblemAsync(await PostConfirmAsync(traveller.Client, draft.Id, 5, 9), HttpStatusCode.UnprocessableEntity, "reservation.passengers_mismatch");

        // Format error: empty first name → 400.
        var invalid = await traveller.Client.PostAsJsonAsync(
            $"/api/reservations/{draft.Id}/confirm",
            new { passengers = new[] { new { seatNumber = 5, firstName = "", lastName = "Yolcu" }, new { seatNumber = 6, firstName = "Ali", lastName = "Yolcu" } } },
            Ct);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);

        // Someone else cannot confirm (404: the reservation's existence is not leaked either).
        var other = await NewTravellerAsync();
        await AssertProblemAsync(await PostConfirmAsync(other.Client, draft.Id, 5, 6), HttpStatusCode.NotFound, "reservation.not_found");

        var confirmed = await ConfirmAsync(traveller.Client, draft);

        Assert.Equal(ReservationStatus.PendingPayment, confirmed.Status);
        Assert.Equal(draft.ExpiresAt, confirmed.ExpiresAt);
        Assert.All(confirmed.Items, item => Assert.Equal("Ayşe", item.Passenger!.FirstName));
        Assert.Equal(["Yolcu5", "Yolcu6"], confirmed.Items.Select(i => i.Passenger!.LastName));

        // If no contact e-mail is given, the account's e-mail is used.
        Assert.False(string.IsNullOrWhiteSpace(confirmed.ContactEmail));

        // Second confirmation: no longer a draft.
        await AssertProblemAsync(await PostConfirmAsync(traveller.Client, draft.Id, 5, 6), HttpStatusCode.Conflict, "reservation.not_draft");
    }

    [Fact]
    public async Task Expired_hold_counts_as_free_for_reads_and_new_holds_before_any_cleanup_job_runs()
    {
        var tripId = await FindTripAsync();
        var first = await NewTravellerAsync();
        var second = await NewTravellerAsync();

        var draft = await HoldAsync(first.Client, tripId, 20, 21);
        await ExpireHoldAsync(draft);

        // In the database the rows still say "Held" / "Draft": the cleanup job has not run.
        Assert.Equal(TripSeatStatus.Held, (await SeatRowsAsync(tripId))[20].Status);

        // Read: the seat appears free, the reservation appears expired.
        var seats = (await second.Client.GetFromJsonAsync<List<TripSeatDto>>($"/api/trips/{tripId}/seats", Json, Ct))!;
        Assert.All(seats.Where(s => s.Number is 20 or 21), s => Assert.Equal(TripSeatStatus.Available, s.Status));
        Assert.Equal(ReservationStatus.Expired, (await GetReservationAsync(first.Client, draft.Id)).Status);

        var expiredList = await first.Client.GetFromJsonAsync<PagedResult<ReservationDto>>("/api/reservations?status=Expired", Json, Ct);
        var draftList = await first.Client.GetFromJsonAsync<PagedResult<ReservationDto>>("/api/reservations?status=Draft", Json, Ct);
        Assert.Equal(draft.Id, Assert.Single(expiredList!.Items).Id);
        Assert.Empty(draftList!.Items);

        // Write: the old owner cannot confirm, pay or cancel.
        await AssertProblemAsync(await PostConfirmAsync(first.Client, draft.Id, 20, 21), HttpStatusCode.Conflict, "reservation.expired");
        await AssertProblemAsync(await PostPaymentAsync(first.Client, draft.Id, NewKey()), HttpStatusCode.Conflict, "reservation.expired");
        await AssertProblemAsync(await first.Client.PostAsync($"/api/reservations/{draft.Id}/cancel", null, Ct), HttpStatusCode.Conflict, "reservation.expired");

        // New hold: another passenger can take the same seats.
        var taken = await HoldAsync(second.Client, tripId, 20, 21);
        var seat = (await SeatRowsAsync(tripId))[20];

        Assert.Equal(second.UserId, seat.HeldByUserId);
        Assert.Equal(taken.ExpiresAt, seat.HeldUntil);
    }

    [Fact]
    public async Task Reservations_are_visible_to_their_owner_the_trip_company_admin_and_admin_only()
    {
        var poyrazTrip = await FindTripAsync("poyraz");
        var bozkirTrip = await FindTripAsync("bozkir");
        var owner = await NewTravellerAsync();
        var stranger = await NewTravellerAsync();

        var poyrazReservation = await HoldAsync(owner.Client, poyrazTrip, 1);
        var bozkirReservation = await HoldAsync(owner.Client, bozkirTrip, 1);
        await HoldAsync(stranger.Client, poyrazTrip, 2);

        // The list contains only their own reservations, newest to oldest.
        var mine = (await owner.Client.GetFromJsonAsync<PagedResult<ReservationDto>>("/api/reservations", Json, Ct))!;
        Assert.Equal(2, mine.TotalCount);
        Assert.Equal([bozkirReservation.Id, poyrazReservation.Id], mine.Items.Select(r => r.Id));
        Assert.All(mine.Items, r => Assert.Equal(owner.UserId, r.UserId));

        var paged = (await owner.Client.GetFromJsonAsync<PagedResult<ReservationDto>>("/api/reservations?page=2&pageSize=1", Json, Ct))!;
        Assert.Equal(poyrazReservation.Id, Assert.Single(paged.Items).Id);
        Assert.Equal(2, paged.TotalCount);

        // Another passenger: 404.
        await AssertProblemAsync(await stranger.Client.GetAsync($"/api/reservations/{poyrazReservation.Id}", Ct), HttpStatusCode.NotFound, "reservation.not_found");

        // Poyraz's admin sees their own company's reservation, not Bozkır's.
        var poyrazId = await Factory.GetCompanyIdAsync("poyraz");
        var bozkirId = await Factory.GetCompanyIdAsync("bozkir");
        var poyrazAdmin = Factory.CreateClientAs(Roles.CompanyAdmin, companyId: poyrazId);
        var admin = Factory.CreateClientAs(Roles.Admin);

        Assert.Equal(HttpStatusCode.OK, (await poyrazAdmin.GetAsync($"/api/reservations/{poyrazReservation.Id}", Ct)).StatusCode);
        await AssertProblemAsync(await poyrazAdmin.GetAsync($"/api/reservations/{bozkirReservation.Id}", Ct), HttpStatusCode.NotFound, "reservation.not_found");
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync($"/api/reservations/{bozkirReservation.Id}", Ct)).StatusCode);

        // Admin list: the company admin is pinned to their own company.
        var poyrazList = (await poyrazAdmin.GetFromJsonAsync<PagedResult<ReservationDto>>("/api/admin/reservations", Json, Ct))!;
        Assert.Equal(2, poyrazList.TotalCount);
        Assert.All(poyrazList.Items, r => Assert.Equal(poyrazId, r.Trip.Company.Id));

        await AssertProblemAsync(await poyrazAdmin.GetAsync($"/api/admin/reservations?companyId={bozkirId}", Ct), HttpStatusCode.Forbidden, "company.forbidden");

        var all = (await admin.GetFromJsonAsync<PagedResult<ReservationDto>>("/api/admin/reservations", Json, Ct))!;
        var bozkirOnly = (await admin.GetFromJsonAsync<PagedResult<ReservationDto>>($"/api/admin/reservations?companyId={bozkirId}", Json, Ct))!;
        var byTrip = (await admin.GetFromJsonAsync<PagedResult<ReservationDto>>($"/api/admin/reservations?tripId={poyrazTrip}", Json, Ct))!;
        Assert.Equal(3, all.TotalCount);
        Assert.Equal(bozkirReservation.Id, Assert.Single(bozkirOnly.Items).Id);
        Assert.Equal(2, byTrip.TotalCount);

        // A passenger cannot access the admin list.
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.Client.GetAsync("/api/admin/reservations", Ct)).StatusCode);
    }
}
