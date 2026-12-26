namespace TripWise.Application.Features.Auth;

/// <summary>Oturum sahibi kullanıcı. Arayüzdeki <c>User</c> tipinin karşılığıdır.</summary>
/// <param name="CompanyId">Yalnızca CompanyAdmin için dolu.</param>
public sealed record UserDto(Guid Id, string Email, string FullName, IReadOnlyList<string> Roles, Guid? CompanyId);

/// <summary>
/// Kayıt, giriş ve yenileme uç noktalarının ortak yanıtı. Arayüzdeki <c>AuthResponse</c> tipinin karşılığıdır.
/// </summary>
/// <param name="AccessToken">Kısa ömürlü JWT; her istekte <c>Authorization: Bearer</c> başlığında gönderilir.</param>
/// <param name="RefreshToken">
/// Uzun ömürlü, tek kullanımlık rastgele dizge. Yalnızca <c>/api/auth/refresh</c> ve <c>/api/auth/logout</c>
/// uç noktalarına gönderilir; her yenilemede yenisiyle değişir.
/// </param>
/// <param name="ExpiresAt">Erişim belirtecinin bitiş zamanı (UTC).</param>
public sealed record AuthResponse(string AccessToken, string RefreshToken, DateTime ExpiresAt, UserDto User);
