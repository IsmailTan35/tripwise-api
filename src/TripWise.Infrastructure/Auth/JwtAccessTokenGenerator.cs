using System.Text;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using TripWise.Application.Common.Security;
using TripWise.Application.Features.Auth;

namespace TripWise.Infrastructure.Auth;

/// <summary>
/// Erişim belirtecini (JWT) üretir. Api katmanındaki doğrulama (<c>AuthenticationInstaller</c>) ile aynı
/// <see cref="JwtOptions"/> değerlerini ve aynı talep adlarını (<see cref="TripWiseClaimTypes"/>) kullanır;
/// üreten ve doğrulayan taraf bu iki ortak tip sayesinde uyumlu kalır.
/// </summary>
internal sealed class JwtAccessTokenGenerator(IOptions<JwtOptions> options, TimeProvider timeProvider) : IAccessTokenGenerator
{
    public AccessToken Create(UserDto user)
    {
        ArgumentNullException.ThrowIfNull(user);

        var jwt = options.Value;

        // JWT'deki zamanlar saniye duyarlıdır; yanıttaki expiresAt belirteçteki "exp" ile birebir aynı olsun diye
        // şimdiki zamanın saniye altı kesilir.
        var now = timeProvider.GetUtcNow().UtcDateTime;
        now = new DateTime(now.Ticks - (now.Ticks % TimeSpan.TicksPerSecond), DateTimeKind.Utc);
        var expiresAt = now.AddMinutes(jwt.AccessTokenMinutes);

        var claims = new Dictionary<string, object>
        {
            [TripWiseClaimTypes.UserId] = user.Id.ToString(),
            [TripWiseClaimTypes.Email] = user.Email,
            [TripWiseClaimTypes.Name] = user.FullName,

            // Dizi olarak yazılır: tek rolde bile JSON'da ["Passenger"] görünür, istemci hep aynı biçimi okur.
            [TripWiseClaimTypes.Role] = user.Roles.ToArray(),

            // jti: belirtecin benzersiz kimliği; günlüklerde tek bir belirteci izlemeye yarar.
            [JwtRegisteredClaimNames.Jti] = Guid.NewGuid().ToString("N"),
        };

        if (user.CompanyId is { } companyId)
        {
            claims[TripWiseClaimTypes.CompanyId] = companyId.ToString();
        }

        var token = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = jwt.Issuer,
            Audience = jwt.Audience,
            Claims = claims,
            IssuedAt = now,
            NotBefore = now,
            Expires = expiresAt,

            // HS256: tek bir gizli anahtarla imzalanır ve aynı anahtarla doğrulanır. Belirteci üreten ve doğrulayan
            // aynı uygulama olduğu için yeterlidir; ayrı servisler doğrulayacak olsaydı RS256 (açık/özel anahtar) gerekirdi.
            SigningCredentials = new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt.SigningKey)),
                SecurityAlgorithms.HmacSha256),
        });

        return new AccessToken(token, expiresAt);
    }
}
