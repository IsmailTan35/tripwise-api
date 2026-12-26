namespace TripWise.Application.Features.Auth;

/// <summary>
/// Parola kuralları. İki yerde uygulanır: doğrulayıcıda (alan bazında Türkçe mesaj için) ve ASP.NET Core
/// Identity'de (son söz; <c>IdentityInstaller</c> aynı sabitleri kullanır).
/// </summary>
public static class PasswordPolicy
{
    public const int MinLength = 8;

    /// <summary>Çok uzun parolayı özetlemek (hash) pahalıdır; üst sınır hizmet engelleme saldırısını önler.</summary>
    public const int MaxLength = 128;
}
