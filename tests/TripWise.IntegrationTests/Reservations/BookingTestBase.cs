using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TripWise.Application.Features.Payments;
using TripWise.Application.Features.Reservations;
using TripWise.Domain.Trips;
using TripWise.Infrastructure.Payments;
using TripWise.Infrastructure.Persistence;
using TripWise.IntegrationTests.Auth;
using TripWise.IntegrationTests.Infrastructure;
using TripWise.IntegrationTests.Trips;

namespace TripWise.IntegrationTests.Reservations;

/// <summary>
/// Common base of the reservation and payment tests. The database and Redis are reset before each test. Passengers are
/// created through the real register endpoint (a reservation is tied to the user table by a foreign key).
/// </summary>
public abstract class BookingTestBase(TripWiseApiFactory factory) : IAsyncLifetime
{
    protected static readonly JsonSerializerOptions Json = CatalogTestSupport.Json;

    protected TripWiseApiFactory Factory { get; } = factory;

    protected static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>The fake payment service of the shared application instance (to see the charges and refunds made).</summary>
    private protected FakePaymentGateway Gateway => Factory.Services.GetRequiredService<FakePaymentGateway>();

    public async ValueTask InitializeAsync() => await Factory.ResetDatabaseAsync();

    public ValueTask DisposeAsync()
    {
        GC.SuppressFinalize(this);
        return ValueTask.CompletedTask;
    }

    /// <summary>Creates a new passenger account and returns a client carrying its token.</summary>
    /// <param name="host">The application instance the client will connect to (default: the shared instance).</param>
    protected async Task<Traveller> NewTravellerAsync(WebApplicationFactory<Program>? host = null)
    {
        var auth = await Factory.CreateAnonymousClient().RegisterAsync(AuthApi.NewEmail(), AuthApi.NewPassword());

        // Replica instances with modified settings use the same signing key; the token is valid on all of them.
        var client = (host ?? Factory).CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);

        return new Traveller(client, auth.User.Id);
    }

    protected async Task<List<Traveller>> NewTravellersAsync(int count, WebApplicationFactory<Program>? host = null)
    {
        var travellers = new List<Traveller>(count);

        for (var i = 0; i < count; i++)
        {
            travellers.Add(await NewTravellerAsync(host));
        }

        return travellers;
    }

    /// <summary>The company's first scheduled trip that departs at least <paramref name="minHoursAhead"/> hours from now.</summary>
    protected async Task<Guid> FindTripAsync(string companySlug = "poyraz", double minHoursAhead = 30)
    {
        var from = DateTime.UtcNow.AddHours(minHoursAhead);

        return await QueryDbAsync(db => db.Trips
            .Where(t => t.Company!.Slug == companySlug && t.Status == TripStatus.Scheduled && t.DepartureAt >= from)
            .OrderBy(t => t.DepartureAt)
            .ThenBy(t => t.Id)
            .Select(t => t.Id)
            .FirstAsync(Ct));
    }

    protected static Task<HttpResponseMessage> PostHoldAsync(HttpClient client, Guid tripId, params int[] seatNumbers) =>
        client.PostAsJsonAsync("/api/reservations", new { tripId, seatNumbers }, Ct);

    protected static async Task<ReservationDto> HoldAsync(HttpClient client, Guid tripId, params int[] seatNumbers)
    {
        var response = await PostHoldAsync(client, tripId, seatNumbers);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<ReservationDto>(Json, Ct))!;
    }

    protected static Task<HttpResponseMessage> PostConfirmAsync(HttpClient client, Guid reservationId, params int[] seatNumbers) =>
        client.PostAsJsonAsync(
            $"/api/reservations/{reservationId}/confirm",
            new
            {
                passengers = seatNumbers.Select(n => new { seatNumber = n, firstName = "Ayşe", lastName = $"Yolcu{n}", gender = "Female" }),
                contactPhone = "+90 555 000 00 00",
            },
            Ct);

    /// <summary>Moves the draft to the pending-payment state by assigning a passenger to every seat.</summary>
    protected static async Task<ReservationDto> ConfirmAsync(HttpClient client, ReservationDto draft)
    {
        var response = await PostConfirmAsync(client, draft.Id, [.. draft.Items.Select(i => i.SeatNumber)]);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<ReservationDto>(Json, Ct))!;
    }

    /// <summary>Holds the seats and confirms: a reservation ready for payment.</summary>
    protected static async Task<ReservationDto> HoldAndConfirmAsync(HttpClient client, Guid tripId, params int[] seatNumbers) =>
        await ConfirmAsync(client, await HoldAsync(client, tripId, seatNumbers));

    protected static object Card(string number = FakeCards.Success, string holder = "AYSE YOLCU") =>
        new { cardNumber = number, cardHolderName = holder, expiryMonth = 12, expiryYear = DateTime.UtcNow.Year + 2, cvv = "123" };

    protected static async Task<HttpResponseMessage> PostPaymentAsync(HttpClient client, Guid reservationId, string? idempotencyKey, object? card = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/reservations/{reservationId}/payments")
        {
            Content = JsonContent.Create(card ?? Card()),
        };

        if (idempotencyKey is not null)
        {
            request.Headers.Add(PaymentErrors.IdempotencyHeader, idempotencyKey);
        }

        return await client.SendAsync(request, Ct);
    }

    protected static async Task<PaymentDto> PayAsync(HttpClient client, Guid reservationId, string? idempotencyKey = null)
    {
        var response = await PostPaymentAsync(client, reservationId, idempotencyKey ?? NewKey());
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<PaymentDto>(Json, Ct))!;
    }

    protected static string NewKey() => Guid.NewGuid().ToString();

    protected static async Task<ReservationDto> GetReservationAsync(HttpClient client, Guid id) =>
        (await client.GetFromJsonAsync<ReservationDto>($"/api/reservations/{id}", Json, Ct))!;

    protected static async Task<string?> ProblemCodeAsync(HttpResponseMessage response) =>
        (await response.ReadProblemAsync()).GetProperty("code").GetString();

    protected static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Equal(code, await ProblemCodeAsync(response));
    }

    protected async Task<T> QueryDbAsync<T>(Func<TripWiseDbContext, Task<T>> query)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        return await query(scope.ServiceProvider.GetRequiredService<TripWiseDbContext>());
    }

    /// <summary>The raw state of the seats in the database (seat number → row).</summary>
    protected Task<Dictionary<int, SeatRow>> SeatRowsAsync(Guid tripId) =>
        QueryDbAsync(db => db.TripSeats
            .AsNoTracking()
            .Where(s => s.TripId == tripId)
            .Select(s => new SeatRow(s.Seat!.Number, s.Status, s.HeldByUserId, s.HeldUntil))
            .ToDictionaryAsync(s => s.Number, Ct));

    /// <summary>
    /// Instead of fast-forwarding the clock, moves the expiry instant of the reservation and its seats into the past: this is
    /// exactly the database equivalent of the "10 minutes have passed" state.
    /// </summary>
    protected async Task ExpireHoldAsync(ReservationDto reservation)
    {
        var past = DateTime.UtcNow.AddMinutes(-1);
        var seatIds = reservation.Items.Select(i => i.TripSeatId).ToList();

        await QueryDbAsync(async db =>
        {
            await db.Reservations.Where(r => r.Id == reservation.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(r => r.ExpiresAt, past), Ct);

            return await db.TripSeats.Where(s => seatIds.Contains(s.Id) && s.Status == TripSeatStatus.Held)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.HeldUntil, past), Ct);
        });
    }

    /// <summary>Moves the trip's departure to <paramref name="hoursFromNow"/> hours from now (refund threshold tests).</summary>
    protected Task SetDepartureAsync(Guid tripId, double hoursFromNow)
    {
        var departure = DateTime.UtcNow.AddHours(hoursFromNow);

        return QueryDbAsync(db => db.Trips.Where(t => t.Id == tripId)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.DepartureAt, departure).SetProperty(t => t.ArrivalAt, departure.AddHours(6)), Ct));
    }

    protected sealed record Traveller(HttpClient Client, Guid UserId);

    protected sealed record SeatRow(int Number, TripSeatStatus Status, Guid? HeldByUserId, DateTime? HeldUntil);
}
