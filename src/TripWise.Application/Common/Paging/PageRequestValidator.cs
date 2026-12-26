using FluentValidation;

namespace TripWise.Application.Common.Paging;

/// <summary>
/// Sayfalama kuralları. Liste sorgusu doğrulayıcıları bundan türeyerek kuralları devralır:
/// <c>class StationListQueryValidator : PageRequestValidator&lt;StationListQuery&gt;</c>.
/// </summary>
public abstract class PageRequestValidator<T> : AbstractValidator<T>
    where T : PageRequest
{
    protected PageRequestValidator()
    {
        RuleFor(x => x.Page)
            .GreaterThanOrEqualTo(1)
            .WithMessage("Sayfa numarası en az 1 olmalıdır.");

        RuleFor(x => x.PageSize)
            .InclusiveBetween(1, PageRequest.MaxPageSize)
            .WithMessage($"Sayfa boyutu 1 ile {PageRequest.MaxPageSize} arasında olmalıdır.");
    }
}
