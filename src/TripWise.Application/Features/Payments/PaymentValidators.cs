using FluentValidation;

namespace TripWise.Application.Features.Payments;

internal sealed class PayReservationRequestValidator : AbstractValidator<PayReservationRequest>
{
    public PayReservationRequestValidator()
    {
        RuleFor(x => x.CardNumber)
            .Cascade(CascadeMode.Stop)
            .NotEmpty().WithMessage("Kart numarası zorunludur.")
            .Must(CardNumbers.IsValid).WithMessage("Kart numarası geçersiz.");

        RuleFor(x => x.CardHolderName)
            .NotEmpty().WithMessage("Kart üzerindeki ad zorunludur.")
            .MaximumLength(150).WithMessage("Kart üzerindeki ad en fazla 150 karakter olabilir.");

        RuleFor(x => x.ExpiryMonth).InclusiveBetween(1, 12).WithMessage("Son kullanma ayı 1 ile 12 arasında olmalıdır.");
        RuleFor(x => x.ExpiryYear).InclusiveBetween(2000, 2100).WithMessage("Son kullanma yılı dört haneli olmalıdır.");

        RuleFor(x => x.Cvv)
            .Cascade(CascadeMode.Stop)
            .NotEmpty().WithMessage("Güvenlik kodu zorunludur.")
            .Matches("^[0-9]{3,4}$").WithMessage("Güvenlik kodu 3 ya da 4 rakam olmalıdır.");
    }
}

public static class CardNumbers
{
    /// <summary>Strips spaces and hyphens: "4242 4242 4242 4242" → "4242424242424242".</summary>
    public static string Normalize(string? cardNumber) =>
        new((cardNumber ?? string.Empty).Where(c => c is not (' ' or '-')).ToArray());

    /// <summary>12-19 digits and the Luhn check (catches a typo before going to the provider).</summary>
    public static bool IsValid(string? cardNumber)
    {
        var digits = Normalize(cardNumber);

        if (digits.Length is < 12 or > 19 || !digits.All(char.IsAsciiDigit))
        {
            return false;
        }

        var sum = 0;

        for (var i = 0; i < digits.Length; i++)
        {
            var digit = digits[digits.Length - 1 - i] - '0';

            // Every second digit from the right is doubled; if it exceeds 9 its digits are summed (or 9 is subtracted).
            if (i % 2 == 1)
            {
                digit *= 2;

                if (digit > 9)
                {
                    digit -= 9;
                }
            }

            sum += digit;
        }

        return sum % 10 == 0;
    }
}
