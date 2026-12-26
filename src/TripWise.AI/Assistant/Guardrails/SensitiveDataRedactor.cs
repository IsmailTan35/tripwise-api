using System.Text.RegularExpressions;

namespace TripWise.AI.Assistant.Guardrails;

/// <summary>
/// Masks card data in the user message before the message goes to the model and is written to the database. The assistant
/// cannot take payment; there is no reason for a card number to reach the model. Because it is masked, the model cannot repeat
/// the number in its answer, and it does not sit in the conversation history or the logs either.
/// </summary>
internal static partial class SensitiveDataRedactor
{
    public const string CardPlaceholder = "[kart numarası gizlendi]";
    public const string SecretPlaceholder = "[gizlendi]";

    /// <returns>The masked text and whether anything was masked.</returns>
    public static (string Text, bool Redacted) Redact(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        var redacted = false;

        // Digit sequences of 13-19 digits, grouped with spaces or dashes; only those that pass the Luhn check are card
        // numbers (a phone or order number mostly does not pass, which reduces false masking).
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

    /// <summary>Luhn check: the last digit of a card number is a check digit computed from the other digits.</summary>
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
