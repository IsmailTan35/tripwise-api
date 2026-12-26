using FluentValidation.TestHelper;
using TripWise.Application.Features.Reservations;
using TripWise.Application.Features.Trips;
using TripWise.Domain.Reservations;

namespace TripWise.UnitTests.Reservations;

public sealed class ReservationRulesTests
{
    private static readonly DateTime Now = new(2026, 12, 26, 9, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Rules_match_the_policy_document()
    {
        // docs/policies/tripwise-odeme-rezervasyon.md: "10 dakika", "en fazla 5 koltuk".
        Assert.Equal(TimeSpan.FromMinutes(10), ReservationRules.HoldDuration);
        Assert.Equal(5, ReservationRules.MaxSeatsPerReservation);
    }

    [Theory]
    [InlineData(ReservationStatus.Draft, -1, ReservationStatus.Expired)]
    [InlineData(ReservationStatus.Draft, 0, ReservationStatus.Expired)]
    [InlineData(ReservationStatus.Draft, 1, ReservationStatus.Draft)]
    [InlineData(ReservationStatus.PendingPayment, -1, ReservationStatus.Expired)]
    [InlineData(ReservationStatus.PendingPayment, 1, ReservationStatus.PendingPayment)]
    [InlineData(ReservationStatus.Expired, -1, ReservationStatus.Expired)]
    public void Unpaid_reservation_past_its_expiry_is_shown_as_expired(ReservationStatus stored, int secondsUntilExpiry, ReservationStatus expected)
    {
        var dto = Dto(stored, Now.AddSeconds(secondsUntilExpiry));

        Assert.Equal(expected, ReservationReader.WithEffectiveStatus(dto, Now).Status);
    }

    [Theory]
    [InlineData(ReservationStatus.Confirmed)]
    [InlineData(ReservationStatus.Cancelled)]
    public void Closed_reservations_keep_their_status(ReservationStatus stored)
    {
        // On a confirmed and on a cancelled reservation ExpiresAt is empty.
        Assert.Equal(stored, ReservationReader.WithEffectiveStatus(Dto(stored, expiresAt: null), Now).Status);
    }

    [Fact]
    public void Draft_command_validator_rejects_empty_duplicate_and_non_positive_seats()
    {
        var validator = new CreateReservationDraftCommandValidator();

        CreateReservationDraftCommand Command(params int[] seats) => new(Guid.NewGuid(), Guid.NewGuid(), seats, ReservationSource.Assistant);

        validator.TestValidate(Command(1, 2, 3)).ShouldNotHaveAnyValidationErrors();
        validator.TestValidate(Command()).ShouldHaveValidationErrorFor(x => x.SeatNumbers);
        validator.TestValidate(Command(4, 4)).ShouldHaveValidationErrorFor(x => x.SeatNumbers);
        validator.TestValidate(Command(0)).ShouldHaveValidationErrorFor(x => x.SeatNumbers);
        validator.TestValidate(Command(1) with { TripId = Guid.Empty }).ShouldHaveValidationErrorFor(x => x.TripId);
    }

    [Fact]
    public void Confirm_validator_requires_named_passengers_with_distinct_seats()
    {
        var validator = new ConfirmReservationRequestValidator();

        validator.TestValidate(new ConfirmReservationRequest([new PassengerInput(1, "Ali", "Yolcu", Gender.Male)])).ShouldNotHaveAnyValidationErrors();

        Assert.False(validator.TestValidate(new ConfirmReservationRequest(null)).IsValid);
        Assert.False(validator.TestValidate(new ConfirmReservationRequest([])).IsValid);
        Assert.False(validator.TestValidate(new ConfirmReservationRequest([new PassengerInput(1, "", "Yolcu")])).IsValid);
        Assert.False(validator.TestValidate(new ConfirmReservationRequest([new PassengerInput(1, "Ali", null)])).IsValid);
        Assert.False(validator.TestValidate(new ConfirmReservationRequest([new PassengerInput(1, "Ali", "Yolcu"), new PassengerInput(1, "Ayşe", "Yolcu")])).IsValid);
        Assert.False(validator.TestValidate(new ConfirmReservationRequest([new PassengerInput(1, "Ali", "Yolcu")], ContactEmail: "e-posta-degil")).IsValid);
    }

    private static ReservationDto Dto(ReservationStatus status, DateTime? expiresAt) => new()
    {
        Id = Guid.NewGuid(),
        Pnr = "ABC234",
        UserId = Guid.NewGuid(),
        Status = status,
        Source = ReservationSource.Web,
        Trip = new ReservationTripDto(
            Guid.NewGuid(),
            new TripCompanyDto(Guid.NewGuid(), "poyraz", "Poyraz Turizm"),
            new TripStopDto("İzmir", "İzmir Otogarı"),
            new TripStopDto("Ankara", "AŞTİ"),
            Now.AddDays(1),
            Now.AddDays(1).AddHours(8)),
        Items = [],
        TotalAmount = 500m,
        Currency = "TRY",
        ExpiresAt = expiresAt,
        CreatedAt = Now.AddMinutes(-9),
        ConfirmedAt = null,
        CancelledAt = null,
        RefundedAmount = 0m,
        ContactEmail = null,
        ContactPhone = null,
    };
}
