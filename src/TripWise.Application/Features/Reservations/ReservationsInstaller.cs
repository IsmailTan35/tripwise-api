using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using TripWise.Application.Common.DependencyInjection;

namespace TripWise.Application.Features.Reservations;

internal sealed class ReservationsInstaller : IServiceInstaller
{
    public void Install(IServiceCollection services, IConfiguration configuration)
    {
        services.AddScoped<ReservationReader>();
        services.AddScoped<IReservationDraftService, ReservationDraftService>();
        services.AddScoped<IReservationService, ReservationService>();
        services.AddScoped<IReservationQueryService, ReservationQueryService>();
        services.AddScoped<IReservationExpirationService, ReservationExpirationService>();
    }
}
