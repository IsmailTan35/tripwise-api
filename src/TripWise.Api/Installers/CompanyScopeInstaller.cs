using Microsoft.AspNetCore.Authorization;
using TripWise.Api.Common.Security;
using TripWise.Application.Common.DependencyInjection;
using TripWise.Application.Common.Security;

namespace TripWise.Api.Installers;

/// <summary>The company scope policy (<see cref="CompanyScope.PolicyName"/>) and its handler.</summary>
internal sealed class CompanyScopeInstaller : IServiceInstaller
{
    public void Install(IServiceCollection services, IConfiguration configuration)
    {
        services.AddAuthorizationBuilder()
            .AddPolicy(CompanyScope.PolicyName, policy => policy
                .RequireAuthenticatedUser()
                .AddRequirements(new CompanyScopeRequirement()));

        // Scoped: the handler uses the request-bound ICurrentUser.
        services.AddScoped<IAuthorizationHandler, CompanyScopeAuthorizationHandler>();
    }
}
