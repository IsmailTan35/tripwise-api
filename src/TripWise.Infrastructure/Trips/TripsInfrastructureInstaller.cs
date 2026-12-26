using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using TripWise.Application.Common.DependencyInjection;
using TripWise.Application.Features.Trips;

namespace TripWise.Infrastructure.Trips;

internal sealed class TripsInfrastructureInstaller : IServiceInstaller
{
    public void Install(IServiceCollection services, IConfiguration configuration)
    {
        services.AddScoped<IBusScheduleLock, SqlServerBusScheduleLock>();
    }
}
