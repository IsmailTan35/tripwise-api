using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TripWise.Application.Common.Telemetry;
using TripWise.Infrastructure.Outbox;

namespace TripWise.Infrastructure.BackgroundJobs;

/// <summary>
/// Outbox kuyruğunu düzenli aralıklarla boşaltır ve kuyruğun durumunu metrik olarak bildirir. Birden çok API kopyası
/// bu işi aynı anda çalıştırabilir: satır sahiplenme tek SQL komutuyla yapıldığı için bir mesajı tek kopya alır
/// (bkz. <see cref="OutboxStore"/>). Burada, süre dolumu işinin aksine, "iki kez yapılması zararsız" denemez:
/// iki kez gönderilen e-posta kullanıcının gördüğü bir hatadır; bu yüzden iş sahipliği satır düzeyinde kurulur.
/// </summary>
internal sealed class OutboxProcessorJob(
    OutboxProcessor processor,
    IServiceScopeFactory scopeFactory,
    IOptions<OutboxOptions> options,
    TimeProvider timeProvider,
    ILogger<OutboxProcessorJob> logger) : PeriodicBackgroundJob(timeProvider, logger)
{
    private readonly TimeProvider _timeProvider = timeProvider;

    protected override string JobName => "outbox-processor";

    protected override bool Enabled => options.Value.Enabled;

    protected override TimeSpan Interval => options.Value.Interval;

    protected override async Task<bool> RunOnceAsync(CancellationToken cancellationToken)
    {
        var claimed = await processor.ProcessBatchAsync(cancellationToken);

        await ReportQueueAsync(cancellationToken);

        return claimed >= options.Value.BatchSize;
    }

    private async Task ReportQueueAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var stats = await scope.ServiceProvider.GetRequiredService<OutboxStore>().GetStatsAsync(cancellationToken);

        var oldestAge = stats.OldestPendingOccurredAt is { } oldest
            ? _timeProvider.GetUtcNow().UtcDateTime - oldest
            : TimeSpan.Zero;

        OutboxMetrics.ReportQueue(stats.Pending, stats.Failed, oldestAge);
    }
}
