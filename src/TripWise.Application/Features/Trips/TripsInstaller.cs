using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using TripWise.Application.Common.DependencyInjection;

namespace TripWise.Application.Features.Trips;

internal sealed class TripsInstaller : IServiceInstaller
{
    public void Install(IServiceCollection services, IConfiguration configuration)
    {
        services.AddScoped<ITripSearchService, TripSearchService>();
        services.AddScoped<ITripSeatService, TripSeatService>();
        services.AddScoped<IAdminTripService, AdminTripService>();
    }
}
