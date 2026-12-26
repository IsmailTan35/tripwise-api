using TripWise.Domain.Common;
using TripWise.Domain.Reservations;

namespace TripWise.UnitTests.Domain;

public sealed class ReservationTests
{
    private static readonly DateTime Now = DomainFixtures.Now;

    private static Reservation NewDraft() =>
        Reservation.CreateDraft(Guid.NewGuid(), Guid.NewGuid(), ReservationSource.Assistant, Now, Now.AddMinutes(10));

    [Fact]
    public void CreateDraft_generates_pnr_and_starts_in_draft()
    {
        var reservation = NewDraft();

        Assert.Equal(ReservationStatus.Draft, reservation.Status);
        Assert.Equal(PnrCode.Length, reservation.Pnr.Length);
        Assert.DoesNotContain(reservation.Pnr, c => c is '0' or 'O' or '1' or 'I');
        Assert.Equal("TRY", reservation.Currency);
    }

    [Fact]
    public void AddItem_accumulates_total_and_rejects_duplicate_seat()
    {
        var reservation = NewDraft();
        var seat = Guid.NewGuid();

        reservation.AddItem(seat, 450.00m);
        reservation.AddItem(Guid.NewGuid(), 520.50m);

        Assert.Equal(970.50m, reservation.TotalAmount);
        Assert.Equal("reservation_duplicate_seat", Assert.Throws<DomainException>(() => reservation.AddItem(seat, 450m)).Code);
    }

    [Fact]
    public void SubmitForPayment_requires_items_and_passengers()
    {
        var reservation = NewDraft();

        Assert.Equal("reservation_empty", Assert.Throws<DomainException>(() => reservation.SubmitForPayment(Now, Now.AddMinutes(10))).Code);

        // The assistant draft reserves the seat without passenger details; a passenger must be assigned before moving on to payment.
        var item = reservation.AddItem(Guid.NewGuid(), 450m);
        Assert.Equal("reservation_missing_passenger", Assert.Throws<DomainException>(() => reservation.SubmitForPayment(Now, Now.AddMinutes(10))).Code);

        reservation.AssignPassenger(item.Id, Guid.NewGuid());
        reservation.SubmitForPayment(Now, Now.AddMinutes(10));

        Assert.Equal(ReservationStatus.PendingPayment, reservation.Status);
    }

    [Fact]
    public void Confirm_assigns_ticket_numbers_and_clears_expiry()
    {
        var reservation = NewDraft();
        reservation.AddItem(Guid.NewGuid(), 450m, Guid.NewGuid());
        reservation.AddItem(Guid.NewGuid(), 450m, Guid.NewGuid());
        reservation.SubmitForPayment(Now, Now.AddMinutes(10));

        reservation.Confirm(Now.AddMinutes(2));

        Assert.Equal(ReservationStatus.Confirmed, reservation.Status);
        Assert.Null(reservation.ExpiresAt);
        Assert.Equal([$"TW-{reservation.Pnr}-01", $"TW-{reservation.Pnr}-02"], reservation.Items.Select(i => i.TicketNumber));
    }

    [Fact]
    public void Confirm_is_rejected_for_draft_and_for_expired_reservation()
    {
        var draft = NewDraft();
        Assert.Equal("reservation_not_pending_payment", Assert.Throws<DomainException>(() => draft.Confirm(Now)).Code);

        var pending = NewDraft();
        pending.AddItem(Guid.NewGuid(), 450m, Guid.NewGuid());
        pending.SubmitForPayment(Now, Now.AddMinutes(10));

        Assert.Equal("reservation_expired", Assert.Throws<DomainException>(() => pending.Confirm(Now.AddMinutes(10))).Code);
    }

    [Fact]
    public void Expire_only_after_deadline_and_never_for_confirmed()
    {
        var reservation = NewDraft();
        reservation.AddItem(Guid.NewGuid(), 450m, Guid.NewGuid());

        Assert.Equal("reservation_not_yet_expired", Assert.Throws<DomainException>(() => reservation.Expire(Now.AddMinutes(9))).Code);

        reservation.Expire(Now.AddMinutes(10));
        Assert.Equal(ReservationStatus.Expired, reservation.Status);

        var confirmed = NewDraft();
        confirmed.AddItem(Guid.NewGuid(), 450m, Guid.NewGuid());
        confirmed.SubmitForPayment(Now, Now.AddMinutes(10));
        confirmed.Confirm(Now);

        Assert.Equal("reservation_not_expirable", Assert.Throws<DomainException>(() => confirmed.Expire(Now.AddDays(1))).Code);
    }

    [Fact]
    public void Cancel_records_reason_and_cannot_be_repeated()
    {
        var reservation = NewDraft();

        reservation.Cancel(Now, "Vazgeçtim");

        Assert.Equal(ReservationStatus.Cancelled, reservation.Status);
        Assert.Equal("Vazgeçtim", reservation.CancellationReason);
        Assert.Equal("reservation_not_cancellable", Assert.Throws<DomainException>(() => reservation.Cancel(Now, null)).Code);
    }
}
