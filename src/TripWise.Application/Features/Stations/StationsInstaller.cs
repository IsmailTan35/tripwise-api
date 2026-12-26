using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using TripWise.Application.Common.DependencyInjection;

namespace TripWise.Application.Features.Stations;

// Özelliğin servis kayıtları. Bu sınıf açılışta kendiliğinden bulunur; Program.cs'e satır eklenmez.
internal sealed class StationsInstaller : IServiceInstaller
{
    public void Install(IServiceCollection services, IConfiguration configuration)
    {
        // Scoped: her HTTP isteği için bir örnek (DbContext ile aynı ömür).
        services.AddScoped<IStationService, StationService>();
    }
}
