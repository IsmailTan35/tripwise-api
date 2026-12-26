using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace TripWise.Infrastructure.BackgroundJobs;

/// <summary>
/// Belirli aralıklarla çalışan arka plan işlerinin ortak tabanı. <see cref="BackgroundService"/>, uygulama açılırken
/// başlatılıp kapanırken durdurulan uzun ömürlü bir görevdir (Node'da süreç içinde çalışan bir <c>setInterval</c>
/// döngüsünün, düzgün kapanma desteği olan karşılığı).
/// </summary>
/// <remarks>
/// İki kural:
/// <list type="bullet">
/// <item><b>Bir turun hatası süreci düşürmez.</b> .NET'te <c>ExecuteAsync</c>'ten çıkan exception varsayılan olarak
/// TÜM uygulamayı durdurur (<c>BackgroundServiceExceptionBehavior.StopHost</c>). Bu yüzden her tur kendi
/// try/catch'i içinde çalışır; hata günlüğe yazılır ve bir sonraki turda yeniden denenir.</item>
/// <item><b>Turlar üst üste binmez.</b> <see cref="PeriodicTimer"/> bir tur bitmeden sonrakini başlatmaz; tur
/// aralıktan uzun sürerse araya giren tikler birleşir.</item>
/// </list>
/// </remarks>
internal abstract partial class PeriodicBackgroundJob(TimeProvider timeProvider, ILogger logger) : BackgroundService
{
    /// <summary>Yapılacak iş birikmişse tek tikte en çok bu kadar tur atılır; sonra bir sonraki tik beklenir.</summary>
    private const int MaxRoundsPerTick = 20;

    protected abstract string JobName { get; }

    protected abstract bool Enabled { get; }

    protected abstract TimeSpan Interval { get; }

    /// <summary>Tek tur. Yapacak iş kalmış olabilirse (ör. tam bir parti işlendiyse) <c>true</c> döner ve hemen yeniden çağrılır.</summary>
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
            // İlk tur rastgele bir gecikmeyle başlar: aynı anda açılan API kopyalarının turları aynı ana denk
            // gelmesin (aynı satırlar için boşuna yarışmasınlar).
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
            // Uygulama kapanıyor: olağan çıkış.
        }

        LogStopped(logger, JobName);
    }

    /// <summary>Bir tik: iş bitene (ya da tur sınırına) kadar <see cref="RunOnceAsync"/> çağırır; hatayı yutar ve günlüğe yazar.</summary>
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
            // Veritabanı kısa süre yoksa, SMTP düşmüşse ya da kodda hata varsa: bu tur kaybedilir, süreç yaşar.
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
