using FluentValidation;
using TripWise.Application.Features.Companies;
using TripWise.Application.Common.Paging;
using TripWise.Domain.Companies;

namespace TripWise.Application.Features.Buses;

internal sealed class BusListQueryValidator : PageRequestValidator<BusListQuery>
{
    public BusListQueryValidator()
    {
        RuleFor(x => x.Search).MaximumLength(100).WithMessage("Arama metni en fazla 100 karakter olabilir.");
    }
}

internal sealed class CreateBusRequestValidator : AbstractValidator<CreateBusRequest>
{
    public CreateBusRequestValidator()
    {
        RuleFor(x => x.CompanyId).NotEmpty().WithMessage("Firma zorunludur.");
        RuleFor(x => x.PlateNumber).PlateNumber();
        RuleFor(x => x.Model).BusModel();

        RuleFor(x => x.Layout)
            .Must(layout => BusLayoutCodes.TryParse(layout, out _))
            .WithMessage($"Düzen {BusLayoutCodes.TwoPlusOne} ya da {BusLayoutCodes.TwoPlusTwo} olmalıdır.");

        RuleFor(x => x.Rows)
            .InclusiveBetween(Bus.MinRows, Bus.MaxRows)
            .WithMessage($"Sıra sayısı {Bus.MinRows} ile {Bus.MaxRows} arasında olmalıdır.");

        RuleFor(x => x.AmenityCodes).AmenityCodes();
    }
}

internal sealed class UpdateBusRequestValidator : AbstractValidator<UpdateBusRequest>
{
    public UpdateBusRequestValidator()
    {
        RuleFor(x => x.PlateNumber).PlateNumber();
        RuleFor(x => x.Model).BusModel();
        RuleFor(x => x.AmenityCodes).AmenityCodes();
        RuleFor(x => x.RowVersion).RequiredRowVersion();
    }
}

internal static class BusRuleExtensions
{
    public static IRuleBuilderOptions<T, string?> PlateNumber<T>(this IRuleBuilder<T, string?> rule) => rule
        .NotEmpty().WithMessage("Plaka zorunludur.")
        .MaximumLength(20).WithMessage("Plaka en fazla 20 karakter olabilir.");

    public static IRuleBuilderOptions<T, string?> BusModel<T>(this IRuleBuilder<T, string?> rule) => rule
        .NotEmpty().WithMessage("Model zorunludur.")
        .MaximumLength(100).WithMessage("Model en fazla 100 karakter olabilir.");

    public static IRuleBuilderOptions<T, IReadOnlyList<string>?> AmenityCodes<T>(this IRuleBuilder<T, IReadOnlyList<string>?> rule) => rule
        .Must(codes => codes is null || (codes.Count <= 20 && codes.All(code => !string.IsNullOrWhiteSpace(code) && code.Length <= 50)))
        .WithMessage("Olanak kodları boş olamaz; en fazla 20 kod verilebilir.");
}
