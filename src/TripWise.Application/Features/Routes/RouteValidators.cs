using FluentValidation;
using TripWise.Application.Features.Companies;
using TripWise.Application.Common.Paging;

namespace TripWise.Application.Features.Routes;

internal sealed class RouteListQueryValidator : PageRequestValidator<RouteListQuery>
{
    public RouteListQueryValidator()
    {
        RuleFor(x => x.Search).MaximumLength(100).WithMessage("Arama metni en fazla 100 karakter olabilir.");
    }
}

internal sealed class CreateRouteRequestValidator : AbstractValidator<CreateRouteRequest>
{
    public const int MaxStops = 20;
    public const int MaxDurationMinutes = 48 * 60;

    public CreateRouteRequestValidator()
    {
        RuleFor(x => x.CompanyId).NotEmpty().WithMessage("Firma zorunludur.");

        RuleFor(x => x.Code)
            .NotEmpty().WithMessage("Güzergâh kodu zorunludur.")
            .MaximumLength(50).WithMessage("Güzergâh kodu en fazla 50 karakter olabilir.");

        RuleFor(x => x.Name).MaximumLength(200).WithMessage("Güzergâh adı en fazla 200 karakter olabilir.");
        RuleFor(x => x.DistanceKm).InclusiveBetween(1, 5000).WithMessage("Mesafe 1 ile 5000 km arasında olmalıdır.");

        // The real owner of the stop rules is the domain model (Route.Create); only the format is checked here so
        // that the client gets field-level errors in a single response.
        RuleFor(x => x.Stops)
            .NotNull().WithMessage("En az iki durak gereklidir.")
            .Must(stops => stops is null || (stops.Count >= 2 && stops.Count <= MaxStops))
            .WithMessage($"Durak sayısı 2 ile {MaxStops} arasında olmalıdır.")
            .Must(stops => stops is null || stops.Count == 0 || stops[0].MinutesFromStart == 0)
            .WithMessage("İlk durağın dakika farkı 0 olmalıdır.")
            .Must(stops => stops is null || stops.Zip(stops.Skip(1)).All(pair => pair.Second.MinutesFromStart > pair.First.MinutesFromStart))
            .WithMessage("Durakların dakika farkı artan sırada olmalıdır.")
            .Must(stops => stops is null || stops.All(s => s.MinutesFromStart <= MaxDurationMinutes))
            .WithMessage("Güzergâh süresi 48 saati aşamaz.")
            .Must(stops => stops is null || stops.Select(s => s.StationId).Distinct().Count() == stops.Count)
            .WithMessage("Aynı durak güzergâhta iki kez yer alamaz.");
    }
}

internal sealed class UpdateRouteRequestValidator : AbstractValidator<UpdateRouteRequest>
{
    public UpdateRouteRequestValidator()
    {
        RuleFor(x => x.Name)
            .NotEmpty().WithMessage("Güzergâh adı zorunludur.")
            .MaximumLength(200).WithMessage("Güzergâh adı en fazla 200 karakter olabilir.");

        RuleFor(x => x.DistanceKm).InclusiveBetween(1, 5000).WithMessage("Mesafe 1 ile 5000 km arasında olmalıdır.");
        RuleFor(x => x.RowVersion).RequiredRowVersion();
    }
}
