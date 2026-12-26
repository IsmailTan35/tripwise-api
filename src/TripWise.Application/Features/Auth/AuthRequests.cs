namespace TripWise.Application.Features.Auth;

// İstek gövdeleri. Alanlar bilerek "string?" (boş olabilir) tanımlıdır: JSON'da alan hiç gelmezse ASP.NET'in
// İngilizce "field is required" hatası yerine doğrulayıcılarımızdaki Türkçe mesaj dönsün. Doğrulayıcı action'dan
// önce çalıştığı için servis bu alanları dolu kabul eder.

/// <summary><c>POST /api/auth/register</c> gövdesi.</summary>
public sealed record RegisterRequest(string? FullName, string? Email, string? Password);

/// <summary><c>POST /api/auth/login</c> gövdesi.</summary>
public sealed record LoginRequest(string? Email, string? Password);

/// <summary><c>POST /api/auth/refresh</c> gövdesi.</summary>
public sealed record RefreshRequest(string? RefreshToken);

/// <summary><c>POST /api/auth/logout</c> gövdesi.</summary>
public sealed record LogoutRequest(string? RefreshToken);

/// <summary>
/// İsteği yapan istemcinin izleri; yenileme belirteciyle birlikte saklanır ("bu oturum hangi cihazdan açıldı").
/// Controller doldurur; böylece servis HttpContext'i tanımak zorunda kalmaz.
/// </summary>
public sealed record ClientInfo(string? IpAddress, string? UserAgent)
{
    public static readonly ClientInfo Unknown = new(null, null);
}
