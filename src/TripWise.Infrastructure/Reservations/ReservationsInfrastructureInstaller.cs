using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TripWise.Application.Common.DependencyInjection;
using TripWise.Application.Common.Persistence;
using TripWise.Application.Features.Reservations;
using TripWise.Infrastructure.Persistence;

namespace TripWise.Infrastructure.Reservations;

internal sealed class ReservationsInfrastructureInstaller : IServiceInstaller
{
    public void Install(IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<SeatLockOptions>().BindConfiguration(SeatLockOptions.SectionName);

        // İade oranları: appsettings.json "Refunds" bölümü (firma slug'ı → basamaklar).
        services.AddOptions<RefundPolicyOptions>().BindConfiguration(RefundPolicyOptions.SectionName);

        // IConnectionMultiplexer tek örnek olduğu için kilit de tek örnektir.
        services.AddSingleton<ISeatHoldLock, RedisSeatHoldLock>();
        services.TryAddSingleton<IDbErrorInspector, SqlServerErrorInspector>();
    }
}
