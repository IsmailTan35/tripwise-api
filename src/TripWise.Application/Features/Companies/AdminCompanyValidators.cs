using FluentValidation;
using TripWise.Application.Common.Paging;

namespace TripWise.Application.Features.Companies;

internal sealed class AdminCompanyListQueryValidator : PageRequestValidator<AdminCompanyListQuery>
{
    public AdminCompanyListQueryValidator()
    {
        RuleFor(x => x.Search).MaximumLength(100).WithMessage("Arama metni en fazla 100 karakter olabilir.");
    }
}

internal sealed class CreateCompanyRequestValidator : AbstractValidator<CreateCompanyRequest>
{
    public CreateCompanyRequestValidator()
    {
        RuleFor(x => x.Name)
            .NotEmpty().WithMessage("Firma adı zorunludur.")
            .MaximumLength(100).WithMessage("Firma adı en fazla 100 karakter olabilir.");

        RuleFor(x => x.Slug)
            .NotEmpty().WithMessage("Kısa ad zorunludur.")
            .MaximumLength(50).WithMessage("Kısa ad en fazla 50 karakter olabilir.")
            .Matches("^[a-z0-9]+(-[a-z0-9]+)*$").WithMessage("Kısa ad yalnızca küçük harf, rakam ve tire içerebilir (ör. ege-yildizi).");

        RuleFor(x => x.SupportEmail).SupportEmail();
        RuleFor(x => x.SupportPhone).SupportPhone();
    }
}

internal sealed class UpdateCompanyRequestValidator : AbstractValidator<UpdateCompanyRequest>
{
    public UpdateCompanyRequestValidator()
    {
        RuleFor(x => x.Name)
            .NotEmpty().WithMessage("Firma adı zorunludur.")
            .MaximumLength(100).WithMessage("Firma adı en fazla 100 karakter olabilir.");

        RuleFor(x => x.SupportEmail).SupportEmail();
        RuleFor(x => x.SupportPhone).SupportPhone();
        RuleFor(x => x.RowVersion).RequiredRowVersion();
    }
}

// "Extension method": thanks to the first parameter starting with this, it is called as RuleFor(...).SupportEmail();
// a rule repeated in two validators lives in one place.
internal static class CompanyRuleExtensions
{
    public static IRuleBuilderOptions<T, string?> SupportEmail<T>(this IRuleBuilder<T, string?> rule) => rule
        .MaximumLength(256).WithMessage("E-posta en fazla 256 karakter olabilir.")
        .EmailAddress().WithMessage("Geçerli bir e-posta adresi girin.");

    public static IRuleBuilderOptions<T, string?> SupportPhone<T>(this IRuleBuilder<T, string?> rule) => rule
        .MaximumLength(30).WithMessage("Telefon en fazla 30 karakter olabilir.");
}
