using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace TripWise.Api.Common.RateLimiting;

/// <summary>
/// Kimlik uç noktalarının hız sınırı politikası. Action'a <c>[EnableRateLimiting(AuthRateLimiterPolicy.Name)]</c>
/// yazılarak uygulanır. Sabit pencere (fixed window): her IP, her uç nokta için pencere başına
/// <see cref="AuthRateLimitOptions.PermitLimit"/> istek yapabilir; fazlası 429 alır.
/// </summary>
/// <remarks>
/// Hesap kilitleme tek bir hesabı korur (bir hesaba 5 hatalı deneme). Hız sınırı ise tek bir kaynaktan gelen
/// toplu denemeyi keser: saldırgan her hesaba birkaç parola deneyerek (password spraying) kilide takılmadan
/// ilerleyebilir; ona engel olan budur.
/// </remarks>
internal sealed class AuthRateLimiterPolicy(IOptions<AuthRateLimitOptions> options) : IRateLimiterPolicy<string>
{
    public const string Name = "auth";

    // Reddedilen isteğin yanıtı tüm politikalar için ortak yerde yazılır (RateLimitingInstaller).
    public Func<OnRejectedContext, CancellationToken, ValueTask>? OnRejected => null;

    /// <summary>
    /// İsteğin hangi "kovaya" düştüğünü söyler. Anahtar uç nokta + istemci IP'sidir: giriş denemeleri yenileme
    /// hakkını tüketmez, bir istemcinin denemeleri başkasını etkilemez.
    /// </summary>
    public RateLimitPartition<string> GetPartition(HttpContext httpContext)
    {
        var settings = options.Value;

        if (!settings.Enabled)
        {
            return RateLimitPartition.GetNoLimiter("auth:disabled");
        }

        var path = httpContext.Request.Path.Value?.ToUpperInvariant();
        var key = $"{path}|{httpContext.Connection.RemoteIpAddress}";

        return RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = settings.PermitLimit,
            Window = TimeSpan.FromSeconds(settings.WindowSeconds),

            // Sınır aşılınca istek kuyruğa alınmaz, hemen reddedilir.
            QueueLimit = 0,
        });
    }
}
