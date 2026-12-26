using TripWise.Application.Common.Results;

namespace TripWise.Application.Features.Auth;

public static class AuthErrors
{
    /// <summary>
    /// The <b>same</b> error is returned for an unknown e-mail, a wrong password and a locked account: the response does
    /// not reveal whether the e-mail is registered or that the correct password was found during a lockout.
    /// </summary>
    public static readonly AppError InvalidCredentials = AppError.Unauthorized(
        "auth.invalid_credentials",
        "E-posta ya da parola hatalı. Art arda hatalı denemelerde hesap bir süreliğine kilitlenir.");

    /// <summary>Shown only to someone who knows the correct password; does not leak the e-mail.</summary>
    public static readonly AppError AccountDisabled = AppError.Forbidden(
        "auth.account_disabled",
        "Hesabınız devre dışı bırakılmış. Destek ile iletişime geçin.");

    public static readonly AppError EmailTaken = AppError.Conflict(
        "auth.email_taken",
        "Bu e-posta adresiyle kayıtlı bir hesap var.");

    /// <summary>An unknown, expired, revoked or reused refresh token.</summary>
    public static readonly AppError InvalidRefreshToken = AppError.Unauthorized(
        "auth.invalid_refresh_token",
        "Oturumunuz sona erdi. Lütfen yeniden giriş yapın.");

    /// <summary>The token is valid but the user no longer exists or is disabled.</summary>
    public static readonly AppError SessionInvalid = AppError.Unauthorized(
        "auth.session_invalid",
        "Oturumunuz geçersiz. Lütfen yeniden giriş yapın.");
}
