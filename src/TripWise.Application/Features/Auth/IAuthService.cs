using TripWise.Application.Common.Results;

namespace TripWise.Application.Features.Auth;

/// <summary>
/// Kayıt, giriş ve oturum yenileme. Uygulaması Infrastructure'dadır çünkü ASP.NET Core Identity'nin
/// <c>UserManager</c> sınıfına ihtiyaç duyar; Application yalnızca bu arayüzü bilir.
/// </summary>
public interface IAuthService
{
    /// <summary>Yolcu hesabı açar ve oturumu başlatır.</summary>
    Task<Result<AuthResponse>> RegisterAsync(RegisterRequest request, ClientInfo client, CancellationToken cancellationToken);

    Task<Result<AuthResponse>> LoginAsync(LoginRequest request, ClientInfo client, CancellationToken cancellationToken);

    /// <summary>Yenileme belirtecini tüketir ve yeni bir çift verir (rotation).</summary>
    Task<Result<AuthResponse>> RefreshAsync(RefreshRequest request, ClientInfo client, CancellationToken cancellationToken);

    /// <summary>Yenileme belirtecini iptal eder. Belirteç bilinmese de başarı döner (bilgi sızdırmaz).</summary>
    Task<Result> LogoutAsync(LogoutRequest request, CancellationToken cancellationToken);

    /// <summary>Erişim belirtecinin sahibi; veriler belirteçten değil veritabanından okunur.</summary>
    Task<Result<UserDto>> GetCurrentUserAsync(CancellationToken cancellationToken);
}
