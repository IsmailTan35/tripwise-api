using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using TripWise.Application.Common.DependencyInjection;
using TripWise.Application.Features.Auth;

namespace TripWise.Infrastructure.Auth;

internal sealed class AuthInstaller : IServiceInstaller
{
    public void Install(IServiceCollection services, IConfiguration configuration)
    {
        services.AddScoped<IAuthService, AuthService>();
        services.AddScoped<RefreshTokenStore>();

        // Stateless (only reads the options and the clock); a single instance is enough.
        services.AddSingleton<IAccessTokenGenerator, JwtAccessTokenGenerator>();
    }
}
