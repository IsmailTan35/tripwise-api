using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TripWise.Application.Features.Reservations;

namespace TripWise.Infrastructure.BackgroundJobs;

/// <summary>Settings of the job that releases expired holds (<c>Jobs:ReservationExpiration</c>).</summary>
public sealed class ReservationExpirationJobOptions
{
    public const string SectionName = "Jobs:ReservationExpiration";

    public bool Enabled { get; init; } = true;

    /// <summary>Round interval (<c>hh:mm:ss</c>). An expired reservation becomes <c>Expired</c> after at most this long.</summary>
    public TimeSpan Interval { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>Maximum number of reservations closed in one round.</summary>
    public int BatchSize { get; init; } = 100;
}

/// <summary>
/// Closes expired draft and payment-pending reservations and releases their seats. The business logic lives in
/// <see cref="IReservationExpirationService"/> in Application; this class only calls it periodically.
/// </summary>
/// <remarks>
/// <b>Multiple API replicas.</b> Every replica runs this job and there is no lock or leader election between them.
/// This is a deliberate choice: two replicas trying to close the same reservation at the same time is <b>harmless</b>.
/// The service writes each reservation with a separate <c>SaveChanges</c> under a <c>RowVersion</c> condition; the first
/// writer wins, the second gets <c>DbUpdateConcurrencyException</c> and skips that reservation. A seat is not released
/// twice, a counter is not incremented twice. Moreover, correctness does not depend on this job at all: an expired hold
/// already counts as free for reads and sales; the job only tidies up the records. Rationale and options:
/// <c>docs/interview/10-arka-plan-isleri-ve-gozlemlenebilirlik.md</c>.
/// </remarks>
internal sealed partial class ReservationExpirationJob(
    IServiceScopeFactory scopeFactory,
    IOptions<ReservationExpirationJobOptions> options,
    TimeProvider timeProvider,
    ILogger<ReservationExpirationJob> logger) : PeriodicBackgroundJob(timeProvider, logger)
{
    private readonly ILogger _logger = logger;

    protected override string JobName => "reservation-expiration";

    protected override bool Enabled => options.Value.Enabled;

    protected override TimeSpan Interval => options.Value.Interval;

    protected override async Task<bool> RunOnceAsync(CancellationToken cancellationToken)
    {
        var batchSize = options.Value.BatchSize;

        await using var scope = scopeFactory.CreateAsyncScope();
        var expired = await scope.ServiceProvider.GetRequiredService<IReservationExpirationService>()
            .ExpireDueAsync(batchSize, cancellationToken);

        if (expired > 0)
        {
            LogExpired(_logger, expired);
        }

        // A full batch means more are waiting behind it; continue without waiting for the next tick.
        return expired >= batchSize;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Süresi dolan {Count} rezervasyon kapatıldı ve koltukları bırakıldı.")]
    private static partial void LogExpired(ILogger logger, int count);
}
