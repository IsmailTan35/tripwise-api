using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using TripWise.Application.Common.DependencyInjection;
using TripWise.Infrastructure.Outbox;

namespace TripWise.Infrastructure.BackgroundJobs;

internal sealed class BackgroundJobsInstaller : IServiceInstaller
{
    public void Install(IServiceCollection services, IConfiguration configuration)
    {
        // ValidateOnStart: a broken setting (e.g. a zero interval) fails at application startup, not on the first round.
        services.AddOptions<ReservationExpirationJobOptions>()
            .BindConfiguration(ReservationExpirationJobOptions.SectionName)
            .Validate(o => o.Interval > TimeSpan.Zero && o.BatchSize > 0, "Jobs:ReservationExpiration: Interval ve BatchSize sıfırdan büyük olmalıdır.")
            .ValidateOnStart();

        services.AddOptions<OutboxOptions>()
            .BindConfiguration(OutboxOptions.SectionName)
            .Validate(
                o => o.Interval > TimeSpan.Zero && o.BatchSize > 0 && o.Lease > TimeSpan.Zero && o.MaxAttempts > 0
                    && o.RetryBaseDelay > TimeSpan.Zero && o.RetryMaxDelay >= o.RetryBaseDelay,
                "Jobs:Outbox: Interval, BatchSize, Lease, MaxAttempts ve RetryBaseDelay sıfırdan büyük; RetryMaxDelay en az RetryBaseDelay kadar olmalıdır.")
            .ValidateOnStart();

        services.AddScoped<OutboxStore>();
        services.AddSingleton<OutboxProcessor>();

        // AddHostedService: the class is registered as a singleton; StartAsync is called when the host starts, StopAsync when it stops.
        services.AddHostedService<ReservationExpirationJob>();
        services.AddHostedService<OutboxProcessorJob>();
    }
}
