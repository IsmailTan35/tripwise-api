using FluentValidation;
using TripWise.Application.Common.Paging;

namespace TripWise.Application.Features.Trips;

// For HTTP requests FluentValidationFilter runs this class automatically. Because the assistant tool does not go through
// HTTP, it asks for IValidator<TripSearchQuery> and calls it itself (model parameters must be validated on the server).
internal sealed class TripSearchQueryValidator : PageRequestValidator<TripSearchQuery>
{
    public const int MaxCityLength = 100;
    public const int MaxSlugLength = 50;

    public TripSearchQueryValidator()
    {
        RuleFor(x => x.Origin)
            .NotEmpty().WithMessage("Kalkış şehri zorunludur.")
            .MaximumLength(MaxCityLength).WithMessage($"Kalkış şehri en fazla {MaxCityLength} karakter olabilir.");

        RuleFor(x => x.Destination)
            .NotEmpty().WithMessage("Varış şehri zorunludur.")
            .MaximumLength(MaxCityLength).WithMessage($"Varış şehri en fazla {MaxCityLength} karakter olabilir.");

        RuleFor(x => x.Date)
            .NotNull().WithMessage("Tarih zorunludur (yyyy-MM-dd).");

        RuleFor(x => x.TimeWindow)
            .IsInEnum().WithMessage("Zaman dilimi night, morning, afternoon ya da evening olmalıdır.");

        RuleFor(x => x.MaxPrice)
            .GreaterThan(0).WithMessage("En yüksek fiyat pozitif olmalıdır.");

        RuleFor(x => x.Company)
            .MaximumLength(MaxSlugLength).WithMessage($"Firma kısa adı en fazla {MaxSlugLength} karakter olabilir.");
    }
}
