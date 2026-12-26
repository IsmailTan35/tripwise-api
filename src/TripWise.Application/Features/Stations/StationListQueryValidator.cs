using FluentValidation;
using TripWise.Application.Common.Paging;

namespace TripWise.Application.Features.Stations;

// Sayfalama kuralları taban sınıftan gelir; burada yalnızca bu sorguya özgü kurallar eklenir.
internal sealed class StationListQueryValidator : PageRequestValidator<StationListQuery>
{
    public const int MaxTextLength = 100;

    public StationListQueryValidator()
    {
        RuleFor(x => x.City)
            .MaximumLength(MaxTextLength)
            .WithMessage($"Şehir en fazla {MaxTextLength} karakter olabilir.");

        RuleFor(x => x.Search)
            .MaximumLength(MaxTextLength)
            .WithMessage($"Arama metni en fazla {MaxTextLength} karakter olabilir.");
    }
}
