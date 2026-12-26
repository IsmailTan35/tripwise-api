using System.Text.RegularExpressions;

namespace TripWise.AI.Assistant.Guardrails;

/// <summary>
/// Kullanıcı mesajındaki kart bilgisini, mesaj modele gitmeden ve veritabanına yazılmadan önce maskeler. Asistan
/// ödeme alamaz; kart numarasının modele ulaşması için hiçbir neden yoktur. Maskelendiği için model numarayı
/// cevabında tekrar edemez, konuşma geçmişinde ve günlüklerde de durmaz.
/// </summary>
internal static partial class SensitiveDataRedactor
{
    public const string CardPlaceholder = "[kart numarası gizlendi]";
    public const string SecretPlaceholder = "[gizlendi]";

    /// <returns>Maskelenmiş metin ve bir şey maskelenip maskelenmediği.</returns>
    public static (string Text, bool Redacted) Redact(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        var redacted = false;

        // 13-19 haneli, boşluk ya da tire ile gruplanmış sayı dizileri; yalnızca Luhn denetiminden geçenler kart
        // numarasıdır (telefon ya da sipariş numarası çoğunlukla geçmez, yanlış maskeleme azalır).
        var result = CardNumber().Replace(text, match =>
        {
            var digits = string.Concat(match.Value.Where(char.IsAsciiDigit));

            if (digits.Length is < 13 or > 19 || !PassesLuhn(digits))
            {
                return match.Value;
            }

            redacted = true;
            return CardPlaceholder;
        });

        result = SecurityCode().Replace(result, match =>
        {
            redacted = true;
            return $"{match.Groups[1].Value} {SecretPlaceholder}";
        });

        result = Expiry().Replace(result, match =>
        {
            redacted = true;
            return $"{match.Groups[1].Value} {SecretPlaceholder}";
        });

        return (result, redacted);
    }

    /// <summary>Luhn sağlaması: kart numaralarının son hanesi, diğer hanelerden hesaplanan denetim hanesidir.</summary>
    internal static bool PassesLuhn(string digits)
    {
        var sum = 0;
        var doubleIt = false;

        for (var i = digits.Length - 1; i >= 0; i--)
        {
            var digit = digits[i] - '0';

            if (doubleIt)
            {
                digit *= 2;

                if (digit > 9)
                {
                    digit -= 9;
                }
            }

            sum += digit;
            doubleIt = !doubleIt;
        }

        return sum % 10 == 0;
    }

    [GeneratedRegex(@"(?<!\d)\d(?:[ -]?\d){12,18}(?!\d)")]
    private static partial Regex CardNumber();

    [GeneratedRegex(@"\b(cvv2?|cvc2?|güvenlik kodu|guvenlik kodu)\s*[:=]?\s*\d{3,4}\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SecurityCode();

    [GeneratedRegex(@"\b(son kullanma(?: tarihi)?|skt|expiry|exp)\s*[:=]?\s*\d{1,2}\s*/\s*\d{2,4}\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Expiry();
}
