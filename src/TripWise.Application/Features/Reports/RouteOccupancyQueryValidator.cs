using FluentValidation;

namespace TripWise.Application.Features.Reports;

internal sealed class RouteOccupancyQueryValidator : AbstractValidator<RouteOccupancyQuery>
{
    public const int MaxRangeDays = 366;

    public RouteOccupancyQueryValidator()
    {
        RuleFor(x => x.From).NotNull().WithMessage("Başlangıç tarihi zorunludur (yyyy-MM-dd).");
        RuleFor(x => x.To).NotNull().WithMessage("Bitiş tarihi zorunludur (yyyy-MM-dd).");

        // When: kural yalnızca iki tarih de verilmişse çalışır (eksik tarih yukarıdaki kurallarda yakalanır).
        When(x => x.From is not null && x.To is not null, () =>
        {
            RuleFor(x => x.To)
                .Must((query, to) => to >= query.From)
                .WithMessage("Bitiş tarihi başlangıç tarihinden önce olamaz.");

            RuleFor(x => x.To)
                .Must((query, to) => to!.Value.DayNumber - query.From!.Value.DayNumber < MaxRangeDays)
                .WithMessage($"Rapor aralığı en fazla {MaxRangeDays} gün olabilir.");
        });
    }
}
