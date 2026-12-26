using System.Text;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using TripWise.Application.Common.Security;
using TripWise.Application.Features.Auth;

namespace TripWise.Infrastructure.Auth;

/// <summary>
/// Generates the access token (JWT). Uses the same <see cref="JwtOptions"/> values and the same claim names
/// (<see cref="TripWiseClaimTypes"/>) as the validation in the Api layer (<c>AuthenticationInstaller</c>);
/// the issuing and validating sides stay in sync thanks to these two shared types.
/// </summary>
internal sealed class JwtAccessTokenGenerator(IOptions<JwtOptions> options, TimeProvider timeProvider) : IAccessTokenGenerator
{
    public AccessToken Create(UserDto user)
    {
        ArgumentNullException.ThrowIfNull(user);

        var jwt = options.Value;

        // Times in a JWT have second precision; the sub-second part of the current time is truncated so that
        // expiresAt in the response is exactly the same as "exp" in the token.
        var now = timeProvider.GetUtcNow().UtcDateTime;
        now = new DateTime(now.Ticks - (now.Ticks % TimeSpan.TicksPerSecond), DateTimeKind.Utc);
        var expiresAt = now.AddMinutes(jwt.AccessTokenMinutes);

        var claims = new Dictionary<string, object>
        {
            [TripWiseClaimTypes.UserId] = user.Id.ToString(),
            [TripWiseClaimTypes.Email] = user.Email,
            [TripWiseClaimTypes.Name] = user.FullName,

            // Written as an array: even with a single role the JSON shows ["Passenger"], so the client always reads the same shape.
            [TripWiseClaimTypes.Role] = user.Roles.ToArray(),

            // jti: the token's unique identifier; useful for tracing a single token in the logs.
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

            // HS256: signed with a single secret key and validated with the same key. Sufficient because the same application
            // issues and validates the token; if separate services validated it, RS256 (public/private key) would be needed.
            SigningCredentials = new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt.SigningKey)),
                SecurityAlgorithms.HmacSha256),
        });

        return new AccessToken(token, expiresAt);
    }
}
