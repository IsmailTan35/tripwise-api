using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using TripWise.Api.Common;
using TripWise.Api.Common.RateLimiting;
using TripWise.Application.Common.Security;
using TripWise.Application.Features.Auth;

namespace TripWise.Api.Controllers;

/// <summary>Kayıt, giriş ve oturum yönetimi.</summary>
[Route("api/auth")]
[Tags("Auth")]
public sealed class AuthController(IAuthService auth) : ApiControllerBase
{
    private ClientInfo Client => new(HttpContext.Connection.RemoteIpAddress?.ToString(), Request.Headers.UserAgent.ToString());

    /// <summary>Yolcu hesabı açar ve oturumu başlatır.</summary>
    [HttpPost("register")]
    [AllowAnonymous]
    [EnableRateLimiting(AuthRateLimiterPolicy.Name)]
    [ProducesResponseType<AuthResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status429TooManyRequests, "application/problem+json")]
    public async Task<ActionResult<AuthResponse>> Register(RegisterRequest request, CancellationToken cancellationToken) =>
        FromResult(await auth.RegisterAsync(request, Client, cancellationToken));

    /// <summary>E-posta ve parola ile giriş. Hatalı e-posta ve hatalı parola aynı yanıtı alır.</summary>
    [HttpPost("login")]
    [AllowAnonymous]
    [EnableRateLimiting(AuthRateLimiterPolicy.Name)]
    [ProducesResponseType<AuthResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status429TooManyRequests, "application/problem+json")]
    public async Task<ActionResult<AuthResponse>> Login(LoginRequest request, CancellationToken cancellationToken) =>
        FromResult(await auth.LoginAsync(request, Client, cancellationToken));

    /// <summary>
    /// Yenileme belirtecini yeni bir erişim + yenileme çiftiyle değiştirir. Gönderilen belirteç bir daha
    /// kullanılamaz; yeniden gönderilirse kullanıcının tüm oturumları kapatılır.
    /// </summary>
    // Erişim belirteci istenmez: bu uç nokta tam da erişim belirtecinin süresi dolduğunda çağrılır.
    [HttpPost("refresh")]
    [AllowAnonymous]
    [EnableRateLimiting(AuthRateLimiterPolicy.Name)]
    [ProducesResponseType<AuthResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status429TooManyRequests, "application/problem+json")]
    public async Task<ActionResult<AuthResponse>> Refresh(RefreshRequest request, CancellationToken cancellationToken) =>
        FromResult(await auth.RefreshAsync(request, Client, cancellationToken));

    /// <summary>Yenileme belirtecini iptal eder. Belirteç bilinmese de 204 döner.</summary>
    // Erişim belirteci istenmez: süresi dolmuş olabilir ve kullanıcı yine de çıkış yapabilmelidir.
    // Yenileme belirtecine sahip olmak, onu iptal etmek için yeterli yetkidir.
    [HttpPost("logout")]
    [AllowAnonymous]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    public async Task<ActionResult> Logout(LogoutRequest request, CancellationToken cancellationToken) =>
        FromResult(await auth.LogoutAsync(request, cancellationToken));

    /// <summary>Oturum sahibi kullanıcı.</summary>
    [HttpGet("me")]
    [Authorize(Policy = Policies.Authenticated)]
    [ProducesResponseType<UserDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")]
    public async Task<ActionResult<UserDto>> Me(CancellationToken cancellationToken) =>
        FromResult(await auth.GetCurrentUserAsync(cancellationToken));
}
