using System.Diagnostics.Metrics;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TripWise.Application.Common.Telemetry;
using TripWise.Application.Features.Reservations;
using TripWise.Domain.Reservations;
using TripWise.Domain.Trips;
using TripWise.IntegrationTests.Infrastructure;
using TripWise.IntegrationTests.Reservations;

namespace TripWise.IntegrationTests.BackgroundJobs;

/// <summary>
/// The job that releases expired holds. Two claims: (1) the running job closes an expired reservation on its own and
/// frees the seats; (2) if several API replicas run the job at the same time, the result is as if a single replica ran
/// (each reservation is closed exactly once, each seat is released exactly once).
/// </summary>
[Collection(IntegrationTestGroup.Name)]
public sealed class ReservationExpirationJobTests(TripWiseApiFactory factory) : BookingTestBase(factory)
{
    private static readonly int[] HeldSeats = [1, 2, 3];

    [Fact]
    public async Task Running_job_expires_due_reservations_and_frees_their_seats_on_its_own()
    {
        var tripId = await FindTripAsync();
        var traveller = await NewTravellerAsync();
        var other = await NewTravellerAsync();

        var draft = await HoldAsync(traveller.Client, tripId, 1, 2);
        var pending = await HoldAndConfirmAsync(traveller.Client, tripId, 3);
        var live = await HoldAsync(other.Client, tripId, 4);

        await ExpireHoldAsync(draft);
        await ExpireHoldAsync(pending);

        // An API replica with the job enabled and a short interval: the test does not call the service, it only waits.
        await using var replica = Factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Jobs:ReservationExpiration:Enabled", "true");
            builder.UseSetting("Jobs:ReservationExpiration:Interval", "00:00:00.200");
        });

        _ = replica.Services;

        await WaitUntilAsync(async () =>
            await QueryDbAsync(db => db.Reservations.CountAsync(r => r.Status == ReservationStatus.Expired, Ct)) == 2);

        var seats = await SeatRowsAsync(tripId);
        Assert.All(HeldSeats, n =>
        {
            Assert.Equal(TripSeatStatus.Available, seats[n].Status);
            Assert.Null(seats[n].HeldByUserId);
        });

        // The hold that has not expired was left untouched.
        Assert.Equal(TripSeatStatus.Held, seats[4].Status);
        Assert.Equal(ReservationStatus.Draft, (await GetReservationAsync(other.Client, live.Id)).Status);
    }

    [Fact]
    public async Task Parallel_job_instances_expire_each_reservation_and_release_each_seat_exactly_once()
    {
        const int Reservations = 16;
        const int Instances = 6;

        var tripId = await FindTripAsync();
        var traveller = await NewTravellerAsync();

        for (var seat = 1; seat <= Reservations; seat++)
        {
            await ExpireHoldAsync(await HoldAsync(traveller.Client, tripId, seat));
        }

        long expiredMeasured = 0;
        long releasedMeasured = 0;

        using var listener = new MeterListener
        {
            InstrumentPublished = (instrument, meterListener) =>
            {
                if (instrument.Meter.Name == TripWiseTelemetry.SourceName)
                {
                    meterListener.EnableMeasurementEvents(instrument);
                }
            },
        };

        listener.SetMeasurementEventCallback<long>((instrument, value, _, _) =>
        {
            switch (instrument.Name)
            {
                case "tripwise.reservations.expired":
                    Interlocked.Add(ref expiredMeasured, value);
                    break;
                case "tripwise.seats.released":
                    Interlocked.Add(ref releasedMeasured, value);
                    break;
            }
        });

        listener.Start();

        // Six "replicas" see the same expired reservations at the same time and all try to close them.
        using var start = new Barrier(Instances);

        var counts = await Task.WhenAll(Enumerable.Range(0, Instances).Select(_ => Task.Run(
            async () =>
            {
                await using var scope = Factory.Services.CreateAsyncScope();
                var service = scope.ServiceProvider.GetRequiredService<IReservationExpirationService>();

                start.SignalAndWait(Ct);
                return await service.ExpireDueAsync(100, Ct);
            },
            Ct)));

        // The winners add up to exactly the number of reservations: none was closed twice, none was skipped.
        Assert.Equal(Reservations, counts.Sum());

        Assert.Equal(
            Reservations,
            await QueryDbAsync(db => db.Reservations.CountAsync(r => r.Status == ReservationStatus.Expired, Ct)));

        var seats = await SeatRowsAsync(tripId);
        Assert.All(Enumerable.Range(1, Reservations), n => Assert.Equal(TripSeatStatus.Available, seats[n].Status));

        // The side effect also happens exactly once: the counters increased only in the instance that won the write.
        Assert.Equal(Reservations, Interlocked.Read(ref expiredMeasured));
        Assert.Equal(Reservations, Interlocked.Read(ref releasedMeasured));

        // Second round: no work left to do.
        Assert.Equal(0, await ExpireOnceAsync());
    }

    [Fact]
    public async Task Expiration_racing_with_a_new_hold_never_releases_the_new_owner_s_seat()
    {
        var tripId = await FindTripAsync();
        var first = await NewTravellerAsync();
        var second = await NewTravellerAsync();

        var stale = await HoldAsync(first.Client, tripId, 5);
        await ExpireHoldAsync(stale);

        // The expiration job and the passenger re-holding the seat run at the same time.
        var expire = Task.Run(ExpireOnceAsync, Ct);
        var hold = Task.Run(() => PostHoldAsync(second.Client, tripId, 5), Ct);

        await expire;
        var response = await hold;

        // The job closes the old reservation right away or on the next round.
        await ExpireOnceAsync();
        Assert.Equal(ReservationStatus.Expired, (await GetReservationAsync(first.Client, stale.Id)).Status);

        var seat = (await SeatRowsAsync(tripId))[5];

        if (response.IsSuccessStatusCode)
        {
            // If the new hold won, the seat is theirs; the job did not release it.
            Assert.Equal(TripSeatStatus.Held, seat.Status);
            Assert.Equal(second.UserId, seat.HeldByUserId);
        }
        else
        {
            // If the job won the race, the passenger got 409 and the seat is free; if they retry they get it.
            Assert.Equal(System.Net.HttpStatusCode.Conflict, response.StatusCode);
            Assert.Equal(TripSeatStatus.Available, seat.Status);
        }
    }

    private async Task<int> ExpireOnceAsync()
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IReservationExpirationService>().ExpireDueAsync(100, Ct);
    }

    private static async Task WaitUntilAsync(Func<Task<bool>> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(20);

        while (!await condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "Arka plan işi 20 saniyede beklenen durumu üretmedi.");
            await Task.Delay(150, Ct);
        }
    }
}
