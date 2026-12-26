using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using TripWise.Application.Common.DependencyInjection;

namespace TripWise.Application.Features.Stations;

// The feature's service registrations. This class is discovered automatically at startup; no line is added to Program.cs.
internal sealed class StationsInstaller : IServiceInstaller
{
    public void Install(IServiceCollection services, IConfiguration configuration)
    {
        // Scoped: one instance per HTTP request (the same lifetime as the DbContext).
        services.AddScoped<IStationService, StationService>();
    }
}
