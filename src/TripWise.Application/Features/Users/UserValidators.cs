using FluentValidation;
using TripWise.Application.Common.Paging;
using TripWise.Application.Common.Security;

namespace TripWise.Application.Features.Users;

internal sealed class UserListQueryValidator : PageRequestValidator<UserListQuery>
{
    public const int MaxSearchLength = 100;

    public UserListQueryValidator()
    {
        RuleFor(x => x.Search)
            .MaximumLength(MaxSearchLength)
            .WithMessage($"Arama metni en fazla {MaxSearchLength} karakter olabilir.");

        RuleFor(x => x.Role)
            .Must(role => Roles.All.Contains(role!))
            .When(x => !string.IsNullOrEmpty(x.Role))
            .WithMessage($"Geçersiz rol. Geçerli roller: {string.Join(", ", Roles.All)}.");
    }
}

internal sealed class SetUserRolesRequestValidator : AbstractValidator<SetUserRolesRequest>
{
    public SetUserRolesRequestValidator()
    {
        RuleFor(x => x.Roles)
            .Cascade(CascadeMode.Stop)
            .NotEmpty().WithMessage("En az bir rol verilmelidir.")
            .Must(roles => roles!.All(role => Roles.All.Contains(role)))
            .WithMessage($"Geçersiz rol. Geçerli roller: {string.Join(", ", Roles.All)}.")
            .Must(roles => roles!.Distinct(StringComparer.Ordinal).Count() == roles!.Count)
            .WithMessage("Aynı rol birden fazla kez verilemez.");
    }
}

internal sealed class AssignCompanyRequestValidator : AbstractValidator<AssignCompanyRequest>
{
    public AssignCompanyRequestValidator()
    {
        // NotEmpty, "Guid?" için yalnızca null'ı yakalar; sıfır Guid (0000...) ayrıca reddedilir.
        RuleFor(x => x.CompanyId)
            .Must(companyId => companyId is not null && companyId != Guid.Empty)
            .WithMessage("Firma kimliği zorunludur.");
    }
}
