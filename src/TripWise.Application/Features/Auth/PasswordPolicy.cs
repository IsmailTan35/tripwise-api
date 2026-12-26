namespace TripWise.Application.Features.Auth;

/// <summary>
/// Password rules. Enforced in two places: in the validator (for per-field Turkish messages) and in ASP.NET Core
/// Identity (the final say; <c>IdentityInstaller</c> uses the same constants).
/// </summary>
public static class PasswordPolicy
{
    public const int MinLength = 8;

    /// <summary>Hashing a very long password is expensive; the upper bound prevents a denial-of-service attack.</summary>
    public const int MaxLength = 128;
}
