using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace TripWise.Application.Features.Payments;

internal static class PaymentRequestHash
{
    /// <summary>
    /// İsteğin parmak izi (SHA-256, hex). Aynı anahtar ikinci kez geldiğinde "aynı istek mi?" sorusu bununla
    /// yanıtlanır. Ham gövde yerine alanlardan kurulur; böylece JSON'daki boşluk ya da alan sırası farkı
    /// "farklı istek" sayılmaz. Kart bilgisi saklanmaz, yalnızca özeti saklanır.
    /// </summary>
    public static string Compute(Guid reservationId, PayReservationRequest request)
    {
        var canonical = string.Join(
            '|',
            reservationId.ToString("N"),
            CardNumbers.Normalize(request.CardNumber),
            request.CardHolderName?.Trim().ToUpperInvariant(),
            request.ExpiryMonth.ToString(CultureInfo.InvariantCulture),
            request.ExpiryYear.ToString(CultureInfo.InvariantCulture),
            request.Cvv?.Trim());

        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
    }
}
