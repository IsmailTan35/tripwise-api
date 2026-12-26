using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TripWise.Application.Common.Telemetry;
using TripWise.Infrastructure.Outbox;

namespace TripWise.Infrastructure.BackgroundJobs;

/// <summary>
/// Drains the outbox queue at regular intervals and reports the queue's state as metrics. Several API replicas
/// can run this job at the same time: rows are claimed with a single SQL command, so only one replica gets a message
/// (see <see cref="OutboxStore"/>). Unlike the expiration job, "doing it twice is harmless" does not hold here:
/// an e-mail sent twice is a bug the user sees; that is why work ownership is established at row level.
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
