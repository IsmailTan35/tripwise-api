using Microsoft.AspNetCore.Authorization;
using TripWise.Api.Common.Security;
using TripWise.Application.Common.DependencyInjection;
using TripWise.Application.Common.Security;

namespace TripWise.Api.Installers;

/// <summary>Firma kapsamı politikası (<see cref="CompanyScope.PolicyName"/>) ve işleyicisi.</summary>
internal sealed class CompanyScopeInstaller : IServiceInstaller
{
    public void Install(IServiceCollection services, IConfiguration configuration)
    {
        services.AddAuthorizationBuilder()
            .AddPolicy(CompanyScope.PolicyName, policy => policy
                .RequireAuthenticatedUser()
                .AddRequirements(new CompanyScopeRequirement()));

        // Scoped: işleyici, isteğe bağlı ICurrentUser'ı kullanır.
        services.AddScoped<IAuthorizationHandler, CompanyScopeAuthorizationHandler>();
    }
}
