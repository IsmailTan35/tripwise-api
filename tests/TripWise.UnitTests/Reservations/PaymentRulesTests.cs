using FluentValidation.TestHelper;
using Microsoft.Extensions.Options;
using TripWise.Application.Features.Payments;
using TripWise.Infrastructure.Payments;

namespace TripWise.UnitTests.Reservations;

public sealed class PaymentRulesTests
{
    private static readonly PayReservationRequest ValidRequest = new("4242 4242 4242 4242", "Ayşe Yolcu", 12, 2030, "123");

    [Theory]
    [InlineData(FakeCards.Success)]
    [InlineData(FakeCards.Declined)]
    [InlineData(FakeCards.InsufficientFunds)]
    [InlineData(FakeCards.Timeout)]
    [InlineData(FakeCards.LostResponse)]
    [InlineData(FakeCards.Slow)]
    [InlineData("4242 4242 4242 4242")]
    [InlineData("4242-4242-4242-4242")]
    public void Every_test_card_passes_the_luhn_check(string cardNumber)
    {
        Assert.True(CardNumbers.IsValid(cardNumber));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("4242424242424241")]
    [InlineData("42424242")]
    [InlineData("4242 4242 4242 424X")]
    [InlineData("42424242424242424242424")]
    public void Malformed_card_numbers_are_rejected(string? cardNumber)
    {
        Assert.False(CardNumbers.IsValid(cardNumber));
    }

    [Fact]
    public void Validator_accepts_a_valid_request_and_names_each_invalid_field()
    {
        var validator = new PayReservationRequestValidator();

        validator.TestValidate(ValidRequest).ShouldNotHaveAnyValidationErrors();

        var result = validator.TestValidate(new PayReservationRequest("1234", " ", 13, 26, "12a"));

        result.ShouldHaveValidationErrorFor(x => x.CardNumber);
        result.ShouldHaveValidationErrorFor(x => x.CardHolderName);
        result.ShouldHaveValidationErrorFor(x => x.ExpiryMonth);
        result.ShouldHaveValidationErrorFor(x => x.ExpiryYear);
        result.ShouldHaveValidationErrorFor(x => x.Cvv);
    }

    [Fact]
    public void Request_hash_ignores_formatting_but_changes_with_any_meaningful_field()
    {
        var reservationId = Guid.NewGuid();
        var hash = PaymentRequestHash.Compute(reservationId, ValidRequest);

        Assert.Equal(64, hash.Length);

        // Same request: separators, leading/trailing whitespace and letter case in the name make no difference.
        Assert.Equal(hash, PaymentRequestHash.Compute(reservationId, ValidRequest with { CardNumber = "4242-4242-4242-4242", CardHolderName = "  ayşe yolcu " }));

        // A different request.
        Assert.NotEqual(hash, PaymentRequestHash.Compute(Guid.NewGuid(), ValidRequest));
        Assert.NotEqual(hash, PaymentRequestHash.Compute(reservationId, ValidRequest with { CardNumber = FakeCards.Slow }));
        Assert.NotEqual(hash, PaymentRequestHash.Compute(reservationId, ValidRequest with { ExpiryMonth = 11 }));
        Assert.NotEqual(hash, PaymentRequestHash.Compute(reservationId, ValidRequest with { ExpiryYear = 2031 }));
        Assert.NotEqual(hash, PaymentRequestHash.Compute(reservationId, ValidRequest with { Cvv = "124" }));
    }

    [Fact]
    public async Task Fake_gateway_charges_once_per_idempotency_key_and_never_refunds_more_than_it_charged()
    {
        var gateway = new FakePaymentGateway(Microsoft.Extensions.Options.Options.Create(new FakePaymentOptions()), TimeProvider.System);
        var card = new PaymentCard(FakeCards.Success, "AYSE YOLCU", 12, DateTime.UtcNow.Year + 1, "123");
        var ct = TestContext.Current.CancellationToken;

        var first = await gateway.ChargeAsync(new ChargeRequest("anahtar-1", 500m, "TRY", card, "test"), ct);
        var again = await gateway.ChargeAsync(new ChargeRequest("anahtar-1", 500m, "TRY", card, "test"), ct);
        var other = await gateway.ChargeAsync(new ChargeRequest("anahtar-2", 500m, "TRY", card, "test"), ct);

        Assert.True(first.Succeeded);
        Assert.Equal(first.Reference, again.Reference);
        Assert.NotEqual(first.Reference, other.Reference);
        Assert.Equal(2, gateway.Charges.Count);

        // A refund is also unique per key; the total refund cannot exceed the charge.
        var refund = await gateway.RefundAsync(new RefundRequest("iade-1", first.Reference!, 400m), ct);
        var sameRefund = await gateway.RefundAsync(new RefundRequest("iade-1", first.Reference!, 400m), ct);
        var tooMuch = await gateway.RefundAsync(new RefundRequest("iade-2", first.Reference!, 101m), ct);
        var unknown = await gateway.RefundAsync(new RefundRequest("iade-3", "fake_ch_yok", 10m), ct);

        Assert.True(refund.Succeeded);
        Assert.Equal(refund.Reference, sameRefund.Reference);
        Assert.False(tooMuch.Succeeded);
        Assert.False(unknown.Succeeded);
        Assert.Single(gateway.Refunds);
    }

    [Fact]
    public async Task Fake_gateway_declines_deterministically_by_card()
    {
        var gateway = new FakePaymentGateway(Microsoft.Extensions.Options.Options.Create(new FakePaymentOptions()), TimeProvider.System);
        var ct = TestContext.Current.CancellationToken;

        ChargeRequest Request(string number, int year) =>
            new(Guid.NewGuid().ToString(), 100m, "TRY", new PaymentCard(number, "AYSE YOLCU", 1, year, "123"), "test");

        Assert.Equal("card_declined", (await gateway.ChargeAsync(Request(FakeCards.Declined, 2099), ct)).DeclineCode);
        Assert.Equal("insufficient_funds", (await gateway.ChargeAsync(Request(FakeCards.InsufficientFunds, 2099), ct)).DeclineCode);
        Assert.Equal("expired_card", (await gateway.ChargeAsync(Request(FakeCards.Success, 2020), ct)).DeclineCode);
        Assert.Empty(gateway.Charges);

        // Timeout card: it does not return until the caller's token is cancelled.
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromMilliseconds(100));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => gateway.ChargeAsync(Request(FakeCards.Timeout, 2099), timeout.Token));
        Assert.Empty(gateway.Charges);
    }
}
