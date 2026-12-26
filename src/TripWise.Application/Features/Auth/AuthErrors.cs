using TripWise.Application.Common.Results;

namespace TripWise.Application.Features.Auth;

public static class AuthErrors
{
    /// <summary>
    /// Bilinmeyen e-posta, yanlış parola ve kilitli hesap için <b>aynı</b> hata döner: yanıt, e-postanın kayıtlı
    /// olup olmadığını ya da kilit sırasında doğru parolanın bulunduğunu ele vermez.
    /// </summary>
    public static readonly AppError InvalidCredentials = AppError.Unauthorized(
        "auth.invalid_credentials",
        "E-posta ya da parola hatalı. Art arda hatalı denemelerde hesap bir süreliğine kilitlenir.");

    /// <summary>Yalnızca doğru parolayı bilen kişiye gösterilir; e-posta sızdırmaz.</summary>
    public static readonly AppError AccountDisabled = AppError.Forbidden(
        "auth.account_disabled",
        "Hesabınız devre dışı bırakılmış. Destek ile iletişime geçin.");

    public static readonly AppError EmailTaken = AppError.Conflict(
        "auth.email_taken",
        "Bu e-posta adresiyle kayıtlı bir hesap var.");

    /// <summary>Bilinmeyen, süresi dolmuş, iptal edilmiş ya da yeniden kullanılmış yenileme belirteci.</summary>
    public static readonly AppError InvalidRefreshToken = AppError.Unauthorized(
        "auth.invalid_refresh_token",
        "Oturumunuz sona erdi. Lütfen yeniden giriş yapın.");

    /// <summary>Belirteç geçerli ama kullanıcı artık yok ya da devre dışı.</summary>
    public static readonly AppError SessionInvalid = AppError.Unauthorized(
        "auth.session_invalid",
        "Oturumunuz geçersiz. Lütfen yeniden giriş yapın.");
}
