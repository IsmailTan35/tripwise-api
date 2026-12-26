using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TripWise.Application.Features.Reservations;
using TripWise.Domain.Reservations;
using TripWise.Domain.Trips;
using TripWise.IntegrationTests.Infrastructure;

namespace TripWise.IntegrationTests.Reservations;

/// <summary>The service the background job will call: closes expired reservations and releases the seats.</summary>
[Collection(IntegrationTestGroup.Name)]
public sealed class ReservationExpirationTests(TripWiseApiFactory factory) : BookingTestBase(factory)
{
    private static readonly int[] SeatsOneToThree = [1, 2, 3];

    [Fact]
    public async Task ExpireDue_closes_expired_drafts_and_pending_payments_and_frees_their_seats_only()
    {
        var tripId = await FindTripAsync();
        var traveller = await NewTravellerAsync();
        var other = await NewTravellerAsync();

        var expiredDraft = await HoldAsync(traveller.Client, tripId, 1, 2);
        var expiredPending = await HoldAndConfirmAsync(traveller.Client, tripId, 3);
        var liveDraft = await HoldAsync(other.Client, tripId, 4);

        await ExpireHoldAsync(expiredDraft);
        await ExpireHoldAsync(expiredPending);

        Assert.Equal(2, await ExpireDueAsync());

        var statuses = await QueryDbAsync(db => db.Reservations.AsNoTracking().ToDictionaryAsync(r => r.Id, r => r.Status, Ct));
        Assert.Equal(ReservationStatus.Expired, statuses[expiredDraft.Id]);
        Assert.Equal(ReservationStatus.Expired, statuses[expiredPending.Id]);
        Assert.Equal(ReservationStatus.Draft, statuses[liveDraft.Id]);

        var seats = await SeatRowsAsync(tripId);
        Assert.All(SeatsOneToThree, n =>
        {
            Assert.Equal(TripSeatStatus.Available, seats[n].Status);
            Assert.Null(seats[n].HeldByUserId);
            Assert.Null(seats[n].HeldUntil);
        });
        Assert.Equal(TripSeatStatus.Held, seats[4].Status);

        // No work left to do: the second call changes nothing.
        Assert.Equal(0, await ExpireDueAsync());
    }

    [Fact]
    public async Task ExpireDue_does_not_release_a_seat_that_was_taken_again_after_the_hold_expired()
    {
        var tripId = await FindTripAsync();
        var first = await NewTravellerAsync();
        var second = await NewTravellerAsync();

        var stale = await HoldAsync(first.Client, tripId, 10, 11);
        await ExpireHoldAsync(stale);

        // Before the job ran, number 10 was held again by someone else and number 11 by the same user with a new draft.
        var takenByOther = await HoldAsync(second.Client, tripId, 10);
        var takenAgainBySameUser = await HoldAsync(first.Client, tripId, 11);

        Assert.Equal(1, await ExpireDueAsync());

        var seats = await SeatRowsAsync(tripId);
        Assert.Equal((TripSeatStatus.Held, second.UserId, takenByOther.ExpiresAt), (seats[10].Status, seats[10].HeldByUserId!.Value, seats[10].HeldUntil));
        Assert.Equal((TripSeatStatus.Held, first.UserId, takenAgainBySameUser.ExpiresAt), (seats[11].Status, seats[11].HeldByUserId!.Value, seats[11].HeldUntil));

        Assert.Equal(ReservationStatus.Expired, (await GetReservationAsync(first.Client, stale.Id)).Status);
        Assert.Equal(ReservationStatus.Draft, (await GetReservationAsync(first.Client, takenAgainBySameUser.Id)).Status);
    }

    [Fact]
    public async Task ExpireDue_respects_the_batch_size()
    {
        var tripId = await FindTripAsync();
        var traveller = await NewTravellerAsync();

        foreach (var seat in new[] { 1, 2, 3 })
        {
            await ExpireHoldAsync(await HoldAsync(traveller.Client, tripId, seat));
        }

        Assert.Equal(2, await ExpireDueAsync(batchSize: 2));
        Assert.Equal(1, await ExpireDueAsync(batchSize: 2));
    }

    private async Task<int> ExpireDueAsync(int batchSize = 100)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IReservationExpirationService>().ExpireDueAsync(batchSize, Ct);
    }
}
