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

        // Durum tutmaz (yalnızca ayarları ve saati okur); tek örnek yeter.
        services.AddSingleton<IAccessTokenGenerator, JwtAccessTokenGenerator>();
    }
}
