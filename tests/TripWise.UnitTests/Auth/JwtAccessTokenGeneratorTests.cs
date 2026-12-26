using System.Text;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using TripWise.Application.Common.Security;
using TripWise.Application.Features.Auth;
using TripWise.Infrastructure.Auth;

namespace TripWise.UnitTests.Auth;

public sealed class JwtAccessTokenGeneratorTests
{
    private static readonly JwtOptions Jwt = new()
    {
        SigningKey = new string('k', 48),
        AccessTokenMinutes = 15,
    };

    private static readonly UserDto CompanyAdmin = new(
        Guid.NewGuid(),
        "firma@test.local",
        "Firma Yöneticisi",
        [Roles.CompanyAdmin, Roles.Passenger],
        Guid.NewGuid());

    private static JwtAccessTokenGenerator Generator(TimeProvider? time = null) =>
        new(Options.Create(Jwt), time ?? TimeProvider.System);

    [Fact]
    public void Token_carries_the_shared_claim_names()
    {
        var token = new JsonWebToken(Generator().Create(CompanyAdmin).Value);

        Assert.Equal(CompanyAdmin.Id.ToString(), token.GetClaim(TripWiseClaimTypes.UserId).Value);
        Assert.Equal(CompanyAdmin.Email, token.GetClaim(TripWiseClaimTypes.Email).Value);
        Assert.Equal(CompanyAdmin.FullName, token.GetClaim(TripWiseClaimTypes.Name).Value);
        Assert.Equal(CompanyAdmin.CompanyId.ToString(), token.GetClaim(TripWiseClaimTypes.CompanyId).Value);
        Assert.Equal(
            [Roles.CompanyAdmin, Roles.Passenger],
            token.Claims.Where(c => c.Type == TripWiseClaimTypes.Role).Select(c => c.Value));
        Assert.Equal(Jwt.Issuer, token.Issuer);
        Assert.Equal([Jwt.Audience], token.Audiences);
        Assert.Equal(SecurityAlgorithms.HmacSha256, token.Alg);
    }

    [Fact]
    public void Passenger_token_has_no_company_claim()
    {
        var passenger = new UserDto(Guid.NewGuid(), "yolcu@test.local", "Yolcu", [Roles.Passenger], CompanyId: null);

        var token = new JsonWebToken(Generator().Create(passenger).Value);

        Assert.False(token.TryGetClaim(TripWiseClaimTypes.CompanyId, out _));
    }

    [Fact]
    public void Token_expires_after_the_configured_minutes_and_reports_the_same_instant()
    {
        var now = new DateTimeOffset(2026, 12, 26, 10, 30, 15, 750, TimeSpan.Zero);

        var access = Generator(new FixedTimeProvider(now)).Create(CompanyAdmin);
        var token = new JsonWebToken(access.Value);

        // Sub-second precision is truncated: expiresAt in the response and "exp" in the token are exactly the same.
        var expected = new DateTime(2026, 12, 26, 10, 45, 15, DateTimeKind.Utc);
        Assert.Equal(expected, access.ExpiresAt);
        Assert.Equal(DateTimeKind.Utc, access.ExpiresAt.Kind);
        Assert.Equal(expected, token.ValidTo);
        Assert.Equal(expected.AddMinutes(-Jwt.AccessTokenMinutes), token.ValidFrom);
    }

    [Fact]
    public async Task Token_passes_the_same_validation_the_api_applies()
    {
        var access = Generator().Create(CompanyAdmin);

        var result = await new JsonWebTokenHandler().ValidateTokenAsync(access.Value, ValidationParameters(Jwt.SigningKey));

        Assert.True(result.IsValid, result.Exception?.Message);
        Assert.True(result.ClaimsIdentity.HasClaim(TripWiseClaimTypes.Role, Roles.CompanyAdmin));
    }

    [Fact]
    public async Task Token_is_rejected_when_validated_with_another_key()
    {
        var access = Generator().Create(CompanyAdmin);

        var result = await new JsonWebTokenHandler().ValidateTokenAsync(access.Value, ValidationParameters(new string('x', 48)));

        Assert.False(result.IsValid);
    }

    [Fact]
    public async Task Token_issued_in_the_past_is_expired_now()
    {
        var access = Generator(new FixedTimeProvider(DateTimeOffset.UtcNow.AddHours(-1))).Create(CompanyAdmin);

        var result = await new JsonWebTokenHandler().ValidateTokenAsync(access.Value, ValidationParameters(Jwt.SigningKey));

        Assert.False(result.IsValid);
        Assert.IsType<SecurityTokenExpiredException>(result.Exception);
    }

    [Fact]
    public void Each_token_gets_a_unique_id()
    {
        var generator = Generator();

        var first = new JsonWebToken(generator.Create(CompanyAdmin).Value);
        var second = new JsonWebToken(generator.Create(CompanyAdmin).Value);

        Assert.NotEqual(first.Id, second.Id);
    }

    // The same parameters as AuthenticationInstaller in the Api layer.
    private static TokenValidationParameters ValidationParameters(string signingKey) => new()
    {
        ValidateIssuer = true,
        ValidIssuer = Jwt.Issuer,
        ValidateAudience = true,
        ValidAudience = Jwt.Audience,
        ValidateIssuerSigningKey = true,
        IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(signingKey)),
        ValidateLifetime = true,
        ClockSkew = TimeSpan.FromSeconds(30),
        NameClaimType = TripWiseClaimTypes.UserId,
        RoleClaimType = TripWiseClaimTypes.Role,
    };

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
