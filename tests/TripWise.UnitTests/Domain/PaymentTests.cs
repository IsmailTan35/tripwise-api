using TripWise.Domain.Common;
using TripWise.Domain.Payments;

namespace TripWise.UnitTests.Domain;

public sealed class PaymentTests
{
    private static readonly DateTime Now = DomainFixtures.Now;

    [Fact]
    public void Payment_can_only_be_settled_once()
    {
        var payment = new Payment(Guid.NewGuid(), 450m, "fake", Now);

        payment.MarkSucceeded("ref-1", Now);

        Assert.Equal(PaymentStatus.Succeeded, payment.Status);
        Assert.Equal("payment_not_pending", Assert.Throws<DomainException>(() => payment.MarkFailed("x", Now)).Code);
    }

    [Fact]
    public void Refund_requires_success_and_amount_within_payment()
    {
        var payment = new Payment(Guid.NewGuid(), 450m, "fake", Now);
        Assert.Equal("payment_not_refundable", Assert.Throws<DomainException>(() => payment.Refund(100m, Now)).Code);

        payment.MarkSucceeded("ref-1", Now);
        Assert.Equal("refund_amount_invalid", Assert.Throws<DomainException>(() => payment.Refund(451m, Now)).Code);

        payment.Refund(360m, Now);

        Assert.Equal(PaymentStatus.Refunded, payment.Status);
        Assert.Equal(360m, payment.RefundedAmount);
    }
}
