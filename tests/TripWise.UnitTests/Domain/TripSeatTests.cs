using TripWise.Domain.Common;
using TripWise.Domain.Trips;

namespace TripWise.UnitTests.Domain;

public sealed class TripSeatTests
{
    private static readonly DateTime Now = DomainFixtures.Now;
    private static readonly Guid Alice = Guid.NewGuid();
    private static readonly Guid Bob = Guid.NewGuid();

    private static TripSeat NewSeat() => DomainFixtures.Trip().Seats.First();

    [Fact]
    public void Hold_marks_seat_held_for_user_until_deadline()
    {
        var seat = NewSeat();

        seat.Hold(Alice, Now.AddMinutes(10), Now);

        Assert.Equal(TripSeatStatus.Held, seat.Status);
        Assert.Equal(Alice, seat.HeldByUserId);
        Assert.Equal(Now.AddMinutes(10), seat.HeldUntil);
        Assert.False(seat.IsAvailableAt(Now.AddMinutes(5)));
    }

    [Fact]
    public void Hold_is_rejected_while_another_hold_is_active()
    {
        var seat = NewSeat();
        seat.Hold(Alice, Now.AddMinutes(10), Now);

        var exception = Assert.Throws<DomainException>(() => seat.Hold(Bob, Now.AddMinutes(15), Now.AddMinutes(5)));

        Assert.Equal("seat_not_available", exception.Code);
        Assert.Equal(Alice, seat.HeldByUserId);
    }

    [Fact]
    public void Expired_hold_can_be_taken_over_by_another_user()
    {
        var seat = NewSeat();
        seat.Hold(Alice, Now.AddMinutes(10), Now);

        var later = Now.AddMinutes(11);
        seat.Hold(Bob, later.AddMinutes(10), later);

        Assert.Equal(Bob, seat.HeldByUserId);
    }

    [Fact]
    public void Sell_requires_active_hold_by_same_user()
    {
        var seat = NewSeat();
        seat.Hold(Alice, Now.AddMinutes(10), Now);

        Assert.Equal("seat_not_held_by_user", Assert.Throws<DomainException>(() => seat.Sell(Bob, Now)).Code);
        Assert.Equal("hold_expired", Assert.Throws<DomainException>(() => seat.Sell(Alice, Now.AddMinutes(10))).Code);

        seat.Sell(Alice, Now.AddMinutes(1));

        Assert.Equal(TripSeatStatus.Sold, seat.Status);
        Assert.Null(seat.HeldUntil);
    }

    [Fact]
    public void Sold_seat_cannot_be_held_until_released()
    {
        var seat = NewSeat();
        seat.Hold(Alice, Now.AddMinutes(10), Now);
        seat.Sell(Alice, Now);

        Assert.Throws<DomainException>(() => seat.Hold(Bob, Now.AddDays(1), Now.AddHours(1)));

        seat.Release();

        Assert.Equal(TripSeatStatus.Available, seat.Status);
        Assert.Null(seat.HeldByUserId);
        seat.Hold(Bob, Now.AddDays(1), Now.AddHours(1));
    }
}
