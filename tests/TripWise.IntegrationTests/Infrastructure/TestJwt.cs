using System.Text;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using TripWise.Application.Common.Security;

namespace TripWise.IntegrationTests.Infrastructure;

/// <summary>
/// Creates JWTs for the tests. No fake authentication scheme is used: the token goes through the application's real
/// validation pipeline (signature, issuer, audience, lifetime); only the signing key is test-specific.
/// </summary>
public sealed class TestJwt(JwtOptions options)
{
    public string Create(
        Guid userId,
        IEnumerable<string> roles,
        Guid? companyId = null,
        string? email = null,
        DateTime? expires = null,
        string? signingKey = null,
        string? issuer = null)
    {
        var claims = new Dictionary<string, object>
        {
            [TripWiseClaimTypes.UserId] = userId.ToString(),
            [TripWiseClaimTypes.Email] = email ?? $"{userId:N}@test.local",
            [TripWiseClaimTypes.Role] = roles.ToArray(),
        };

        if (companyId is not null)
        {
            claims[TripWiseClaimTypes.CompanyId] = companyId.Value.ToString();
        }

        var expiresAt = expires ?? DateTime.UtcNow.AddMinutes(10);

        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = issuer ?? options.Issuer,
            Audience = options.Audience,
            Claims = claims,
            NotBefore = expiresAt.AddHours(-1),
            Expires = expiresAt,
            SigningCredentials = new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(signingKey ?? options.SigningKey)),
                SecurityAlgorithms.HmacSha256),
        });
    }
}
