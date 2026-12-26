using Microsoft.AspNetCore.Identity;
using TripWise.Application.Common.Results;
using TripWise.Application.Features.Auth;

namespace TripWise.Infrastructure.Auth;

internal static class IdentityResultExtensions
{
    /// <summary>
    /// Converts Identity's error list to the application's error type: duplicate e-mail → 409, the others a
    /// per-field 400. Returns Turkish messages instead of Identity's English descriptions.
    /// </summary>
    public static AppError ToAppError(this IdentityResult result)
    {
        if (result.Errors.Any(e => e.Code is nameof(IdentityErrorDescriber.DuplicateEmail) or nameof(IdentityErrorDescriber.DuplicateUserName)))
        {
            return AuthErrors.EmailTaken;
        }

        var errors = result.Errors
            .Select(e => (Field: FieldOf(e.Code), Message: MessageOf(e)))
            .GroupBy(e => e.Field, e => e.Message)
            .ToDictionary(group => group.Key, group => group.ToArray());

        return AppError.Validation(errors);
    }

    public static void ThrowIfFailed(this IdentityResult result, string operation)
    {
        if (!result.Succeeded)
        {
            var errors = string.Join("; ", result.Errors.Select(e => $"{e.Code}: {e.Description}"));
            throw new InvalidOperationException($"Identity işlemi başarısız ({operation}): {errors}");
        }
    }

    private static string FieldOf(string code) =>
        code.StartsWith("Password", StringComparison.Ordinal) ? "password" : "email";

    private static string MessageOf(IdentityError error) => error.Code switch
    {
        nameof(IdentityErrorDescriber.PasswordTooShort) => $"Parola en az {PasswordPolicy.MinLength} karakter olmalıdır.",
        nameof(IdentityErrorDescriber.PasswordRequiresDigit) => "Parola en az bir rakam içermelidir.",
        nameof(IdentityErrorDescriber.PasswordRequiresLower) => "Parola en az bir küçük harf içermelidir.",
        nameof(IdentityErrorDescriber.PasswordRequiresUpper) => "Parola en az bir büyük harf içermelidir.",
        nameof(IdentityErrorDescriber.PasswordRequiresNonAlphanumeric) => "Parola en az bir simge içermelidir.",
        nameof(IdentityErrorDescriber.PasswordRequiresUniqueChars) => "Parola yeterince farklı karakter içermelidir.",
        nameof(IdentityErrorDescriber.InvalidEmail) or nameof(IdentityErrorDescriber.InvalidUserName) => "Geçerli bir e-posta adresi girin.",
        _ => error.Description,
    };
}
