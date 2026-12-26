using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TripWise.Application.Features.Knowledge;

namespace TripWise.Infrastructure.Knowledge;

/// <summary>
/// <c>Knowledge:IngestOnStartup</c> açıksa belgeleri API açılırken içe aktarır. Arka planda çalışır: Ollama kapalı
/// ya da yavaş olsa bile API açılır ve istek kabul eder; içe aktarma başarısız olursa yalnızca günlüğe yazılır.
/// </summary>
// BackgroundService: uygulama başlarken ExecuteAsync'i çağıran, uygulama kapanırken iptal eden taban sınıf.
internal sealed partial class KnowledgeStartupIngestion(
    IServiceScopeFactory scopeFactory,
    IOptions<KnowledgeOptions> options,
    ILogger<KnowledgeStartupIngestion> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.IngestOnStartup)
        {
            return;
        }

        // Açılışı bekletmemek için hemen arka plana geçilir.
        await Task.Yield();

        try
        {
            // Servis scoped (DbContext kullanıyor); tekil (singleton) bir arka plan servisi onu kendi açtığı kapsamdan alır.
            await using var scope = scopeFactory.CreateAsyncScope();
            var ingestion = scope.ServiceProvider.GetRequiredService<IKnowledgeIngestionService>();
            var result = await ingestion.IngestAsync(stoppingToken);

            if (result.IsFailure)
            {
                LogSkipped(logger, result.Error.Code, result.Error.Message);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Uygulama kapanıyor.
        }
#pragma warning disable CA1031 // Arka plan işi hiçbir hatayla uygulamayı düşürmemeli; hata günlüğe yazılır.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            LogFailed(logger, exception);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Açılıştaki içe aktarma yapılamadı: {Code} ({Reason})")]
    private static partial void LogSkipped(ILogger logger, string code, string reason);

    [LoggerMessage(Level = LogLevel.Error, Message = "Açılıştaki içe aktarma beklenmeyen bir hatayla durdu.")]
    private static partial void LogFailed(ILogger logger, Exception exception);
}
