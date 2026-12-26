using FluentValidation;

namespace TripWise.Application.Features.Auth;

// Validators are registered automatically and run before the action (FluentValidationFilter).
// Cascade(Stop): the first error for a field is enough; "must not be empty" and "invalid" are not returned together.

internal sealed class RegisterRequestValidator : AbstractValidator<RegisterRequest>
{
    public const int MinFullNameLength = 2;
    public const int MaxFullNameLength = 150;
    public const int MaxEmailLength = 256;

    public RegisterRequestValidator()
    {
        RuleFor(x => x.FullName)
            .Cascade(CascadeMode.Stop)
            .NotEmpty().WithMessage("Ad soyad zorunludur.")
            .Must(name => name!.Trim().Length is >= MinFullNameLength and <= MaxFullNameLength)
            .WithMessage($"Ad soyad {MinFullNameLength} ile {MaxFullNameLength} karakter arasında olmalıdır.");

        RuleFor(x => x.Email)
            .Cascade(CascadeMode.Stop)
            .NotEmpty().WithMessage("E-posta zorunludur.")
            .MaximumLength(MaxEmailLength).WithMessage($"E-posta en fazla {MaxEmailLength} karakter olabilir.")
            .EmailAddress().WithMessage("Geçerli bir e-posta adresi girin.");

        RuleFor(x => x.Password)
            .Cascade(CascadeMode.Stop)
            .NotEmpty().WithMessage("Parola zorunludur.")
            .MinimumLength(PasswordPolicy.MinLength).WithMessage($"Parola en az {PasswordPolicy.MinLength} karakter olmalıdır.")
            .MaximumLength(PasswordPolicy.MaxLength).WithMessage($"Parola en fazla {PasswordPolicy.MaxLength} karakter olabilir.")
            .Must(password => password!.Any(char.IsUpper) && password.Any(char.IsLower) && password.Any(char.IsDigit))
            .WithMessage("Parola en az bir büyük harf, bir küçük harf ve bir rakam içermelidir.");
    }
}

internal sealed class LoginRequestValidator : AbstractValidator<LoginRequest>
{
    public LoginRequestValidator()
    {
        // The password rule is not checked at login: old passwords must still be able to sign in even if the rule
        // is tightened later. Only emptiness and the upper bound are checked.
        RuleFor(x => x.Email)
            .Cascade(CascadeMode.Stop)
            .NotEmpty().WithMessage("E-posta zorunludur.")
            .MaximumLength(RegisterRequestValidator.MaxEmailLength).WithMessage("E-posta çok uzun.");

        RuleFor(x => x.Password)
            .Cascade(CascadeMode.Stop)
            .NotEmpty().WithMessage("Parola zorunludur.")
            .MaximumLength(PasswordPolicy.MaxLength).WithMessage("Parola çok uzun.");
    }
}

internal sealed class RefreshRequestValidator : AbstractValidator<RefreshRequest>
{
    public RefreshRequestValidator()
    {
        RuleFor(x => x.RefreshToken)
            .Cascade(CascadeMode.Stop)
            .NotEmpty().WithMessage("Yenileme belirteci zorunludur.")
            .MaximumLength(RefreshTokenValue.MaxLength).WithMessage("Yenileme belirteci geçersiz.");
    }
}

internal sealed class LogoutRequestValidator : AbstractValidator<LogoutRequest>
{
    public LogoutRequestValidator()
    {
        RuleFor(x => x.RefreshToken)
            .Cascade(CascadeMode.Stop)
            .NotEmpty().WithMessage("Yenileme belirteci zorunludur.")
            .MaximumLength(RefreshTokenValue.MaxLength).WithMessage("Yenileme belirteci geçersiz.");
    }
}
