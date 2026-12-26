using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace TripWise.Infrastructure.BackgroundJobs;

/// <summary>
/// Common base for background jobs that run at fixed intervals. <see cref="BackgroundService"/> is a long-lived
/// task started when the application starts and stopped when it shuts down (the equivalent of an in-process
/// <c>setInterval</c> loop in Node, with graceful shutdown support).
/// </summary>
/// <remarks>
/// Two rules:
/// <list type="bullet">
/// <item><b>A failed round does not bring the process down.</b> In .NET an exception escaping <c>ExecuteAsync</c>
/// stops the WHOLE application by default (<c>BackgroundServiceExceptionBehavior.StopHost</c>). So each round runs
/// inside its own try/catch; the error is logged and retried on the next round.</item>
/// <item><b>Rounds do not overlap.</b> <see cref="PeriodicTimer"/> does not start the next round before one finishes;
/// if a round takes longer than the interval, the ticks that occur in between are coalesced.</item>
/// </list>
/// </remarks>
internal abstract partial class PeriodicBackgroundJob(TimeProvider timeProvider, ILogger logger) : BackgroundService
{
    /// <summary>If work has piled up, at most this many rounds run in a single tick; then the next tick is awaited.</summary>
    private const int MaxRoundsPerTick = 20;

    protected abstract string JobName { get; }

    protected abstract bool Enabled { get; }

    protected abstract TimeSpan Interval { get; }

    /// <summary>A single round. Returns <c>true</c> if work may remain (e.g. a full batch was processed) and is then called again immediately.</summary>
    protected abstract Task<bool> RunOnceAsync(CancellationToken cancellationToken);

    protected sealed override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!Enabled)
        {
            LogDisabled(logger, JobName);
            return;
        }

        LogStarted(logger, JobName, Interval.TotalSeconds);

        try
        {
            // The first round starts after a random delay so that the rounds of API replicas started at the same time
            // do not coincide (and do not race pointlessly for the same rows).
            await Task.Delay(Interval * Random.Shared.NextDouble(), timeProvider, stoppingToken);

            using var timer = new PeriodicTimer(Interval, timeProvider);

            do
            {
                await RunTickAsync(stoppingToken);
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // The application is shutting down: normal exit.
        }

        LogStopped(logger, JobName);
    }

    /// <summary>One tick: calls <see cref="RunOnceAsync"/> until the work is done (or the round limit is reached); swallows and logs errors.</summary>
    internal async Task RunTickAsync(CancellationToken cancellationToken)
    {
        try
        {
            var rounds = 0;

            while (await RunOnceAsync(cancellationToken) && ++rounds < MaxRoundsPerTick)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            // If the database is briefly unavailable, SMTP is down or there is a bug in the code: this round is lost, the process lives on.
            LogTickFailed(logger, exception, JobName);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Arka plan işi başladı: {JobName}, aralık: {IntervalSeconds} sn")]
    private static partial void LogStarted(ILogger logger, string jobName, double intervalSeconds);

    [LoggerMessage(Level = LogLevel.Information, Message = "Arka plan işi kapalı (yapılandırma): {JobName}")]
    private static partial void LogDisabled(ILogger logger, string jobName);

    [LoggerMessage(Level = LogLevel.Information, Message = "Arka plan işi durdu: {JobName}")]
    private static partial void LogStopped(ILogger logger, string jobName);

    [LoggerMessage(Level = LogLevel.Error, Message = "Arka plan işinin turu başarısız oldu; bir sonraki turda yeniden denenecek: {JobName}")]
    private static partial void LogTickFailed(ILogger logger, Exception exception, string jobName);
}
