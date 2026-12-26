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

        // Refund rates: the "Refunds" section of appsettings.json (company slug → tiers).
        services.AddOptions<RefundPolicyOptions>().BindConfiguration(RefundPolicyOptions.SectionName);

        // Because IConnectionMultiplexer is a singleton, the lock is a singleton too.
        services.AddSingleton<ISeatHoldLock, RedisSeatHoldLock>();
        services.TryAddSingleton<IDbErrorInspector, SqlServerErrorInspector>();
    }
}
