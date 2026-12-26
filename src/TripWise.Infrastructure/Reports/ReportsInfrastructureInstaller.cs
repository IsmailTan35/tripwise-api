using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using TripWise.Application.Common.DependencyInjection;
using TripWise.Application.Features.Reports;

namespace TripWise.Infrastructure.Reports;

internal sealed class ReportsInfrastructureInstaller : IServiceInstaller
{
    public void Install(IServiceCollection services, IConfiguration configuration)
    {
        services.AddScoped<IRouteOccupancyReportReader, RouteOccupancyReportReader>();
    }
}
