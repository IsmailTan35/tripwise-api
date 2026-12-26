using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using TripWise.Api.Common.Security;
using TripWise.Application.Common.DependencyInjection;
using TripWise.Application.Common.Security;

namespace TripWise.Api.Installers;

/// <summary>
/// JWT bearer validation, authorization policies and <see cref="ICurrentUser"/>. Token generation and the
/// register/login endpoints are not here; they belong to the identity feature and must use the same
/// <see cref="JwtOptions"/> and the same claim names (<see cref="TripWiseClaimTypes"/>).
/// </summary>
internal sealed class AuthenticationInstaller : IServiceInstaller
{
    public void Install(IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<JwtOptions>()
            .BindConfiguration(JwtOptions.SectionName)
            .Validate(
                jwt => jwt.SigningKey.Length >= JwtOptions.MinSigningKeyLength,
                $"Jwt:SigningKey en az {JwtOptions.MinSigningKeyLength} karakter olmalıdır (Jwt__SigningKey ortam değişkeni; bkz. .env.example).")
            .ValidateOnStart();

        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();

        // The validation parameters are built after JwtOptions is resolved (options pattern: the setting is read late).
        services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
            .Configure<IOptions<JwtOptions>>((bearer, jwtOptions) =>
            {
                var jwt = jwtOptions.Value;

                // Keep claim names as written in the token ("sub", "role"); do not map them to the old long XML names.
                bearer.MapInboundClaims = false;
                bearer.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidIssuer = jwt.Issuer,
                    ValidateAudience = true,
                    ValidAudience = jwt.Audience,
                    ValidateIssuerSigningKey = true,
                    IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt.SigningKey)),
                    ValidateLifetime = true,
                    ClockSkew = TimeSpan.FromSeconds(30),
                    NameClaimType = TripWiseClaimTypes.UserId,
                    RoleClaimType = TripWiseClaimTypes.Role,
                };
            });

        services.AddAuthorizationBuilder()
            .AddPolicy(Policies.Authenticated, policy => policy.RequireAuthenticatedUser())
            .AddPolicy(Policies.AdminOnly, policy => policy.RequireRole(Roles.Admin))
            .AddPolicy(Policies.CompanyStaff, policy => policy.RequireRole(Roles.CompanyAdmin, Roles.Admin));

        services.AddHttpContextAccessor();
        services.AddScoped<ICurrentUser, HttpContextCurrentUser>();
    }
}
