using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TripWise.Application.Common.Messaging;
using TripWise.Application.Common.Telemetry;

namespace TripWise.Infrastructure.Outbox;

/// <summary>
/// Claims one round of messages from the outbox queue and processes them. The delivery guarantee is <b>at least once</b>:
/// <list type="number">
/// <item><b>Claim.</b> Pending rows are claimed with a single SQL command (see <see cref="OutboxStore"/>); two processors
/// cannot claim the same row.</item>
/// <item><b>Process.</b> The handler is called according to the message type (the e-mail is sent). No transaction is open meanwhile.</item>
/// <item><b>Mark.</b> Success: <c>ProcessedAt</c>. Transient error: retry with increasing backoff. Permanent error or
/// attempt limit: <c>FailedAt</c>.</item>
/// </list>
/// If the process crashes between 2 and 3, the row stays unmarked, is claimed again when the lease expires and the
/// message is sent a SECOND time. That is why "exactly once" is not promised; a duplicate must be harmless on the receiving side.
/// </summary>
internal sealed partial class OutboxProcessor(
    IServiceScopeFactory scopeFactory,
    IOptions<OutboxOptions> options,
    TimeProvider timeProvider,
    ILogger<OutboxProcessor> logger)
{
    private DateTime Now => timeProvider.GetUtcNow().UtcDateTime;

    /// <returns>The number of messages claimed in this round (whatever their outcome).</returns>
    public async Task<int> ProcessBatchAsync(CancellationToken cancellationToken)
    {
        var settings = options.Value;
        var claimedAt = Now;
        var leaseUntil = claimedAt + settings.Lease;

        List<ClaimedOutboxMessage> claimed;

        // BackgroundService is a singleton but DbContext lives per request (scoped); the background job opens its
        // own scope. For an HTTP request ASP.NET does this.
        await using (var scope = scopeFactory.CreateAsyncScope())
        {
            claimed = await scope.ServiceProvider.GetRequiredService<OutboxStore>()
                .ClaimAsync(settings.BatchSize, claimedAt, leaseUntil, cancellationToken);
        }

        // No new message is started once the last quarter of the lease is reached: if the lease expires while sending,
        // another processor claims the same message too.
        var startDeadline = leaseUntil - (settings.Lease / 4);

        for (var index = 0; index < claimed.Count; index++)
        {
            if (cancellationToken.IsCancellationRequested || Now >= startDeadline)
            {
                await ReleaseAsync(claimed.Skip(index));
                break;
            }

            await ProcessOneAsync(claimed[index], settings, cancellationToken);
        }

        return claimed.Count;
    }

    private async Task ProcessOneAsync(ClaimedOutboxMessage message, OutboxOptions settings, CancellationToken cancellationToken)
    {
        // A separate scope per message: DbContext state corrupted in one message's handler does not leak into the next.
        await using var scope = scopeFactory.CreateAsyncScope();
        var store = scope.ServiceProvider.GetRequiredService<OutboxStore>();

        using var activity = StartActivity(message);

        try
        {
            var handler = scope.ServiceProvider.GetServices<IOutboxMessageHandler>()
                .FirstOrDefault(h => h.MessageType == message.Type)
                ?? throw new OutboxPermanentException($"Bu mesaj türü için işleyici yok: {message.Type}");

            await handler.HandleAsync(
                new OutboxEnvelope(message.Id, message.Type, message.Payload, message.OccurredAt, message.Attempts),
                cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The application is shutting down: the message was left halfway. It is released so another instance can claim it without waiting for the lease to expire.
            await store.ReleaseAsync(message.Id, message.Attempts, CancellationToken.None);
            throw;
        }
        catch (OutboxPermanentException exception)
        {
            await FailAsync(store, message, activity, exception);
            return;
        }
        catch (Exception exception)
        {
            // Every unknown error counts as transient (SMTP server down, database connection lost...). It is not retried forever.
            if (message.Attempts >= settings.MaxAttempts)
            {
                await FailAsync(store, message, activity, exception);
                return;
            }

            var delay = OutboxBackoff.DelayAfter(message.Attempts, settings.RetryBaseDelay, settings.RetryMaxDelay);

            await store.ScheduleRetryAsync(message.Id, message.Attempts, Now + delay, Describe(exception), CancellationToken.None);

            OutboxMetrics.Retried(message.Type);
            activity?.SetStatus(ActivityStatusCode.Error, exception.Message);
            activity?.SetTag("tripwise.outbox.outcome", OutboxMetrics.Outcomes.Retried);
            LogRetryScheduled(logger, exception, message.Id, message.Type, message.Attempts, delay.TotalSeconds);
            return;
        }

        // Sent; there is no going back now. Marking is not affected by cancellation of the request. If this write fails
        // (database connection lost) the error propagates, the row is claimed again when the lease expires and the
        // message goes out a second time: the price of at-least-once delivery.
        var processedAt = Now;
        await store.MarkProcessedAsync(message.Id, processedAt, CancellationToken.None);

        OutboxMetrics.Sent(message.Type, processedAt - message.OccurredAt);
        activity?.SetTag("tripwise.outbox.outcome", OutboxMetrics.Outcomes.Sent);
        LogSent(logger, message.Id, message.Type, message.Attempts);
    }

    private async Task FailAsync(OutboxStore store, ClaimedOutboxMessage message, Activity? activity, Exception exception)
    {
        await store.MarkFailedAsync(message.Id, message.Attempts, Now, Describe(exception), CancellationToken.None);

        OutboxMetrics.Failed(message.Type);
        activity?.SetStatus(ActivityStatusCode.Error, exception.Message);
        activity?.SetTag("tripwise.outbox.outcome", OutboxMetrics.Outcomes.Failed);
        LogFailedPermanently(logger, exception, message.Id, message.Type, message.Attempts);
    }

    private async Task ReleaseAsync(IEnumerable<ClaimedOutboxMessage> messages)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var store = scope.ServiceProvider.GetRequiredService<OutboxStore>();

        foreach (var message in messages)
        {
            await store.ReleaseAsync(message.Id, message.Attempts, CancellationToken.None);
        }
    }

    /// <summary>
    /// Opens the processing span. The trace context of the request that wrote the message is stored in the row; the span
    /// links to it, so the payment request and the e-mail send appear as a single trace in Grafana. Without a context the trace starts from a root.
    /// </summary>
    private static Activity? StartActivity(ClaimedOutboxMessage message)
    {
        ActivityContext.TryParse(message.TraceParent, traceState: null, isRemote: true, out var parent);

        var activity = TripWiseTelemetry.ActivitySource.StartActivity($"outbox.process {message.Type}", ActivityKind.Consumer, parent);

        activity?.SetTag("messaging.system", "tripwise.outbox");
        activity?.SetTag("messaging.operation.type", "process");
        activity?.SetTag("messaging.message.id", message.Id);
        activity?.SetTag("tripwise.outbox.type", message.Type);
        activity?.SetTag("tripwise.outbox.attempt", message.Attempts);

        return activity;
    }

    private static string Describe(Exception exception) => $"{exception.GetType().Name}: {exception.Message}";

    [LoggerMessage(Level = LogLevel.Information, Message = "Outbox mesajı gönderildi. Mesaj: {MessageId}, tür: {MessageType}, deneme: {Attempt}")]
    private static partial void LogSent(ILogger logger, Guid messageId, string messageType, int attempt);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Outbox mesajı gönderilemedi; yeniden denenecek. Mesaj: {MessageId}, tür: {MessageType}, deneme: {Attempt}, bekleme: {DelaySeconds} sn")]
    private static partial void LogRetryScheduled(ILogger logger, Exception exception, Guid messageId, string messageType, int attempt, double delaySeconds);

    [LoggerMessage(Level = LogLevel.Error, Message = "Outbox mesajı kalıcı olarak başarısız işaretlendi; elle inceleme gerekir. Mesaj: {MessageId}, tür: {MessageType}, deneme: {Attempt}")]
    private static partial void LogFailedPermanently(ILogger logger, Exception exception, Guid messageId, string messageType, int attempt);
}
