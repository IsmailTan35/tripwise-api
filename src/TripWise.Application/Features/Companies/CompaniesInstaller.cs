using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using TripWise.Application.Common.DependencyInjection;

namespace TripWise.Application.Features.Companies;

internal sealed class CompaniesInstaller : IServiceInstaller
{
    public void Install(IServiceCollection services, IConfiguration configuration)
    {
        services.AddScoped<ICompanyService, CompanyService>();
        services.AddScoped<IAdminCompanyService, AdminCompanyService>();
    }
}
