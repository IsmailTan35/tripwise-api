using FluentValidation;
using TripWise.Application.Features.Companies;
using TripWise.Application.Common.Paging;

namespace TripWise.Application.Features.Trips;

internal sealed class AdminTripListQueryValidator : PageRequestValidator<AdminTripListQuery>
{
    public AdminTripListQueryValidator()
    {
        RuleFor(x => x.Status).IsInEnum().WithMessage("Geçersiz sefer durumu.");

        RuleFor(x => x.To)
            .Must((query, to) => to is null || query.From is null || to >= query.From)
            .WithMessage("Bitiş tarihi başlangıç tarihinden önce olamaz.");
    }
}

internal sealed class CreateTripRequestValidator : AbstractValidator<CreateTripRequest>
{
    public CreateTripRequestValidator()
    {
        RuleFor(x => x.RouteId).NotEmpty().WithMessage("Güzergâh zorunludur.");
        RuleFor(x => x.BusId).NotEmpty().WithMessage("Otobüs zorunludur.");
        RuleFor(x => x.DepartureAt).DepartureWithOffset();
        RuleFor(x => x.BasePrice).TripPrice();

        RuleFor(x => x.SingleSeatSurcharge)
            .InclusiveBetween(0, TripRuleExtensions.MaxPrice)
            .WithMessage($"Tekli koltuk farkı 0 ile {TripRuleExtensions.MaxPrice} arasında olmalıdır.");
    }
}

internal sealed class UpdateTripRequestValidator : AbstractValidator<UpdateTripRequest>
{
    public UpdateTripRequestValidator()
    {
        RuleFor(x => x.DepartureAt).DepartureWithOffset();
        RuleFor(x => x.BasePrice).TripPrice();
        RuleFor(x => x.RowVersion).RequiredRowVersion();
    }
}

internal static class TripRuleExtensions
{
    /// <summary>The price column is decimal(10,2); a reasonable upper bound as a business rule.</summary>
    public const decimal MaxPrice = 100_000m;

    // If the time in the JSON carries neither "Z" nor "+03:00", DateTime.Kind arrives as "Unspecified"; which time zone
    // was meant cannot be known. It is rejected instead of guessing.
    public static IRuleBuilderOptions<T, DateTime> DepartureWithOffset<T>(this IRuleBuilder<T, DateTime> rule) => rule
        .Must(value => value != default && value.Kind != DateTimeKind.Unspecified)
        .WithMessage("Kalkış zamanı zorunludur ve saat dilimi içermelidir (ör. 2026-12-27T17:30:00Z).");

    public static IRuleBuilderOptions<T, decimal> TripPrice<T>(this IRuleBuilder<T, decimal> rule) => rule
        .InclusiveBetween(1, MaxPrice)
        .WithMessage($"Taban fiyat 1 ile {MaxPrice} arasında olmalıdır.");
}
