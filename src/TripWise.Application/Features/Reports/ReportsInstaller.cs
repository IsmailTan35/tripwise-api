using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using TripWise.Application.Common.DependencyInjection;

namespace TripWise.Application.Features.Reports;

internal sealed class ReportsInstaller : IServiceInstaller
{
    public void Install(IServiceCollection services, IConfiguration configuration)
    {
        services.AddScoped<IRouteOccupancyReportService, RouteOccupancyReportService>();
    }
}
