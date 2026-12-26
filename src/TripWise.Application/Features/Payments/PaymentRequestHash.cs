using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace TripWise.Application.Features.Payments;

internal static class PaymentRequestHash
{
    /// <summary>
    /// Fingerprint of the request (SHA-256, hex). When the same key arrives a second time, "is it the same request?"
    /// is answered with this. It is built from the fields rather than the raw body, so a difference in JSON whitespace
    /// or field order does not count as a "different request". Card details are not stored, only their hash.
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
