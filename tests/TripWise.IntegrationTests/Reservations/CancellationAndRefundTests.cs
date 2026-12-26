using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using TripWise.Application.Features.Reservations;
using TripWise.Domain.Payments;
using TripWise.Domain.Reservations;
using TripWise.Domain.Trips;
using TripWise.IntegrationTests.Infrastructure;

namespace TripWise.IntegrationTests.Reservations;

/// <summary>
/// Cancellation and refund. Every threshold of the rates is tested one by one in the <c>RefundPolicyTests</c> unit tests; the tests here
/// verify the end-to-end flow (refund to the provider, the seat being freed, the state of the records).
/// </summary>
[Collection(IntegrationTestGroup.Name)]
public sealed class CancellationAndRefundTests(TripWiseApiFactory factory) : BookingTestBase(factory)
{
    private static readonly int[] SeatsOneToThree = [1, 2, 3];
    private static readonly int[] PaidSeats = [4, 5];

    [Fact]
    public async Task Cancelling_an_unpaid_reservation_releases_the_seats_without_any_refund()
    {
        var tripId = await FindTripAsync();
        var traveller = await NewTravellerAsync();
        var draft = await HoldAsync(traveller.Client, tripId, 1, 2);
        var pending = await HoldAndConfirmAsync(traveller.Client, tripId, 3);
        var refundsBefore = Gateway.Refunds.Count;

        var cancelledDraft = await CancelAsync(traveller.Client, draft.Id, "Vazgeçtim");
        var cancelledPending = await CancelAsync(traveller.Client, pending.Id);

        Assert.Equal(ReservationStatus.Cancelled, cancelledDraft.Reservation.Status);
        Assert.Equal(ReservationStatus.Cancelled, cancelledPending.Reservation.Status);
        Assert.Null(cancelledDraft.Refund);
        Assert.NotNull(cancelledDraft.Reservation.CancelledAt);

        var seats = await SeatRowsAsync(tripId);
        Assert.All(SeatsOneToThree, n => Assert.Equal(TripSeatStatus.Available, seats[n].Status));
        Assert.Equal(refundsBefore, Gateway.Refunds.Count);

        // The seat can be taken again immediately.
        var other = await NewTravellerAsync();
        await HoldAsync(other.Client, tripId, 1, 2, 3);

        // A second cancellation and a cancellation by someone else.
        await AssertProblemAsync(await PostCancelAsync(traveller.Client, draft.Id), HttpStatusCode.Conflict, "reservation.not_cancellable");
        await AssertProblemAsync(await PostCancelAsync(other.Client, pending.Id), HttpStatusCode.NotFound, "reservation.not_found");
    }

    [Theory]
    // Company, hours left until departure, expected deduction percentage (docs/policies/*-iade-iptal.md).
    [InlineData("poyraz", 30, 0)]
    [InlineData("poyraz", 5, 20)]
    [InlineData("poyraz", 1, 100)]
    [InlineData("ege-yildizi", 30, 10)]
    [InlineData("ege-yildizi", 10, 30)]
    [InlineData("ege-yildizi", 3, 100)]
    [InlineData("bozkir", 30, 0)]
    [InlineData("bozkir", 10, 15)]
    [InlineData("bozkir", 2, 100)]
    public async Task Cancelling_a_paid_reservation_refunds_by_the_company_policy(string company, int hoursBeforeDeparture, int deductionPercent)
    {
        var tripId = await FindTripAsync(company);
        var traveller = await NewTravellerAsync();
        var reservation = await HoldAndConfirmAsync(traveller.Client, tripId, 4, 5);
        var payment = await PayAsync(traveller.Client, reservation.Id);
        var refundsBefore = Gateway.Refunds.Count;

        // After the ticket is bought, the time left until departure is moved into the desired band (half an hour of slack so the test duration does not cross the boundary).
        await SetDepartureAsync(tripId, hoursBeforeDeparture + 0.5);

        var expectedDeduction = Math.Round(reservation.TotalAmount * deductionPercent / 100m, 2, MidpointRounding.AwayFromZero);
        var expectedRefund = reservation.TotalAmount - expectedDeduction;

        // The preview changes nothing.
        var quote = (await traveller.Client.GetFromJsonAsync<RefundQuoteDto>($"/api/reservations/{reservation.Id}/cancellation-quote", Json, Ct))!;
        Assert.Equal(deductionPercent, quote.DeductionPercent);
        Assert.Equal(expectedRefund, quote.RefundAmount);
        Assert.Equal(hoursBeforeDeparture, quote.HoursBeforeDeparture);
        Assert.Equal(ReservationStatus.Confirmed, (await GetReservationAsync(traveller.Client, reservation.Id)).Status);

        var cancelled = await CancelAsync(traveller.Client, reservation.Id);

        Assert.Equal(ReservationStatus.Cancelled, cancelled.Reservation.Status);
        Assert.Equal(reservation.TotalAmount, cancelled.Refund!.PaidAmount);
        Assert.Equal(deductionPercent, cancelled.Refund.DeductionPercent);
        Assert.Equal(expectedDeduction, cancelled.Refund.DeductionAmount);
        Assert.Equal(expectedRefund, cancelled.Refund.RefundAmount);
        Assert.Equal(expectedRefund, cancelled.Reservation.RefundedAmount);

        // Provider: if there is a refund, exactly one refund, with the right amount and against the right charge; if there is none, no call at all.
        var refunds = Gateway.Refunds.Skip(refundsBefore).ToList();
        var stored = await QueryDbAsync(db => db.Payments.AsNoTracking().SingleAsync(p => p.Id == payment.PaymentId, Ct));

        if (expectedRefund > 0)
        {
            var refund = Assert.Single(refunds);
            Assert.Equal(expectedRefund, refund.Amount);
            Assert.Equal(payment.ProviderReference, refund.ChargeReference);
            Assert.Equal(PaymentStatus.Refunded, stored.Status);
            Assert.Equal(expectedRefund, stored.RefundedAmount);
        }
        else
        {
            Assert.Empty(refunds);
            Assert.Equal(PaymentStatus.Succeeded, stored.Status);
        }

        // The seats are on sale again.
        var seats = await SeatRowsAsync(tripId);
        Assert.All(PaidSeats, n => Assert.Equal(TripSeatStatus.Available, seats[n].Status));

        // Second cancellation: no refund again.
        await AssertProblemAsync(await PostCancelAsync(traveller.Client, reservation.Id), HttpStatusCode.Conflict, "reservation.not_cancellable");
        Assert.Equal(refunds.Count, Gateway.Refunds.Count - refundsBefore);
    }

    [Fact]
    public async Task Paid_reservation_cannot_be_cancelled_after_departure()
    {
        var tripId = await FindTripAsync();
        var traveller = await NewTravellerAsync();
        var reservation = await HoldAndConfirmAsync(traveller.Client, tripId, 7);
        await PayAsync(traveller.Client, reservation.Id);

        await SetDepartureAsync(tripId, hoursFromNow: -0.5);

        await AssertProblemAsync(await PostCancelAsync(traveller.Client, reservation.Id), HttpStatusCode.UnprocessableEntity, "reservation.trip_departed");
        Assert.Equal(ReservationStatus.Confirmed, (await GetReservationAsync(traveller.Client, reservation.Id)).Status);
        Assert.Equal(TripSeatStatus.Sold, (await SeatRowsAsync(tripId))[7].Status);
    }

    [Fact]
    public async Task Parallel_cancellations_of_a_paid_reservation_refund_exactly_once()
    {
        var tripId = await FindTripAsync();
        var traveller = await NewTravellerAsync();
        var reservation = await HoldAndConfirmAsync(traveller.Client, tripId, 9);
        await PayAsync(traveller.Client, reservation.Id);
        var refundsBefore = Gateway.Refunds.Count;

        var responses = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(() => PostCancelAsync(traveller.Client, reservation.Id))));

        // At least one succeeds; the others conflict. Exactly one refund at the provider (the key is tied to the payment id).
        Assert.Contains(responses, r => r.StatusCode == HttpStatusCode.OK);
        Assert.All(responses.Where(r => r.StatusCode != HttpStatusCode.OK), r => Assert.Equal(HttpStatusCode.Conflict, r.StatusCode));

        var refund = Assert.Single(Gateway.Refunds.Skip(refundsBefore));
        Assert.Equal(reservation.TotalAmount, refund.Amount);

        var after = await GetReservationAsync(traveller.Client, reservation.Id);
        Assert.Equal(ReservationStatus.Cancelled, after.Status);
        Assert.Equal(reservation.TotalAmount, after.RefundedAmount);
    }

    private static Task<HttpResponseMessage> PostCancelAsync(HttpClient client, Guid reservationId, string? reason = null) =>
        reason is null
            ? client.PostAsync($"/api/reservations/{reservationId}/cancel", null, Ct)
            : client.PostAsJsonAsync($"/api/reservations/{reservationId}/cancel", new { reason }, Ct);

    private static async Task<ReservationCancellationDto> CancelAsync(HttpClient client, Guid reservationId, string? reason = null)
    {
        var response = await PostCancelAsync(client, reservationId, reason);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<ReservationCancellationDto>(Json, Ct))!;
    }
}
