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
    /// <summary>Boşluk ve tireleri atar: "4242 4242 4242 4242" → "4242424242424242".</summary>
    public static string Normalize(string? cardNumber) =>
        new((cardNumber ?? string.Empty).Where(c => c is not (' ' or '-')).ToArray());

    /// <summary>12-19 rakam ve Luhn sağlaması (yazım hatasını sağlayıcıya gitmeden yakalar).</summary>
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

            // Sağdan her ikinci rakam ikiye katlanır; 9'u aşarsa rakamları toplanır (ya da 9 çıkarılır).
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
