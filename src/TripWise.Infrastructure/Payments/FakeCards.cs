namespace TripWise.Infrastructure.Payments;

/// <summary>
/// Sahte ödeme servisinin tanıdığı kart numaraları (Stripe'ın test kartları düzeninde). Hepsi Luhn sağlamasından
/// geçer. Listede olmayan geçerli her numara başarılı sayılır.
/// </summary>
public static class FakeCards
{
    /// <summary>Başarılı.</summary>
    public const string Success = "4242424242424242";

    /// <summary>Reddedilir: <c>card_declined</c>.</summary>
    public const string Declined = "4000000000000002";

    /// <summary>Reddedilir: <c>insufficient_funds</c>.</summary>
    public const string InsufficientFunds = "4000000000009995";

    /// <summary>Hiç yanıt vermez; tahsilat yapılmaz. Çağıranın zaman aşımı devreye girer.</summary>
    public const string Timeout = "4000000000000044";

    /// <summary>
    /// Tahsilat yapılır ama yanıt "kaybolur" (ilk çağrı zaman aşımına uğrar). Aynı idempotency anahtarıyla
    /// yapılan sonraki çağrı, yapılmış tahsilatı döner. "Sonuç bilinmiyor" durumunu taklit eder.
    /// </summary>
    public const string LostResponse = "4000000000000051";

    /// <summary>Başarılı ama yavaş (<see cref="FakePaymentOptions.SlowCardDelayMilliseconds"/>); yarış testleri için.</summary>
    public const string Slow = "4000000000000069";
}

public sealed class FakePaymentOptions
{
    public const string SectionName = "Payments:Fake";

    public int SlowCardDelayMilliseconds { get; init; } = 1500;
}
