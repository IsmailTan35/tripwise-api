using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TripWise.Application.Common.Messaging;
using TripWise.Application.Common.Telemetry;

namespace TripWise.Infrastructure.Outbox;

/// <summary>
/// Outbox kuyruğundan bir tur mesaj alır ve işler. Teslim garantisi <b>en az bir kez</b>dir:
/// <list type="number">
/// <item><b>Al.</b> Bekleyen satırlar tek SQL komutuyla sahiplenilir (bkz. <see cref="OutboxStore"/>); iki işleyici
/// aynı satırı alamaz.</item>
/// <item><b>İşle.</b> Mesaj türüne göre işleyici çağrılır (e-posta gönderilir). Bu sırada açık transaction yoktur.</item>
/// <item><b>İşaretle.</b> Başarı: <c>ProcessedAt</c>. Geçici hata: artan beklemeyle yeniden dene. Kalıcı hata ya da
/// deneme sınırı: <c>FailedAt</c>.</item>
/// </list>
/// 2 ile 3 arasında süreç çökerse satır işaretlenmeden kalır, kira dolunca yeniden alınır ve mesaj İKİNCİ kez
/// gönderilir. "Tam bir kez" bu yüzden vaat edilmez; yinelenme alıcı tarafta zararsız olmalıdır.
/// </summary>
internal sealed partial class OutboxProcessor(
    IServiceScopeFactory scopeFactory,
    IOptions<OutboxOptions> options,
    TimeProvider timeProvider,
    ILogger<OutboxProcessor> logger)
{
    private DateTime Now => timeProvider.GetUtcNow().UtcDateTime;

    /// <returns>Bu turda alınan mesaj sayısı (sonuçları ne olursa olsun).</returns>
    public async Task<int> ProcessBatchAsync(CancellationToken cancellationToken)
    {
        var settings = options.Value;
        var claimedAt = Now;
        var leaseUntil = claimedAt + settings.Lease;

        List<ClaimedOutboxMessage> claimed;

        // BackgroundService tek örnektir (singleton) ama DbContext istek başına (scoped) yaşar; arka plan işi kendi
        // kapsamını (scope) kendi açar. HTTP isteğinde bunu ASP.NET yapar.
        await using (var scope = scopeFactory.CreateAsyncScope())
        {
            claimed = await scope.ServiceProvider.GetRequiredService<OutboxStore>()
                .ClaimAsync(settings.BatchSize, claimedAt, leaseUntil, cancellationToken);
        }

        // Kiranın son çeyreğine girildiyse yeni mesaja başlanmaz: gönderim sürerken kira dolarsa aynı mesajı başka
        // bir işleyici de alır.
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
        // Mesaj başına ayrı kapsam: bir mesajın işleyicisinde bozulan DbContext durumu sonrakine taşmaz.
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
            // Uygulama kapanıyor: mesaj yarıda kaldı. Geri bırakılır ki kira dolmasını beklemeden başka bir örnek alsın.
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
            // Bilinmeyen her hata geçici sayılır (SMTP sunucusu kapalı, veritabanı koptu...). Sonsuza kadar denenmez.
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

        // Gönderildi; artık geri dönüş yok. İşaretleme isteğin iptalinden etkilenmez. Bu yazım başarısız olursa
        // (veritabanı koptu) hata yukarı çıkar, satır kira dolunca yeniden alınır ve mesaj ikinci kez gider:
        // en az bir kez teslimin bedeli.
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
    /// İşleme izini (span) açar. Mesajı yazan isteğin iz bağlamı satırda saklıdır; iz ona bağlanır ve ödeme isteği ile
    /// e-posta gönderimi Grafana'da tek iz olarak görünür. Bağlam yoksa iz kökten başlar.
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
