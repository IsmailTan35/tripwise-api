using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TripWise.Application.Features.Knowledge;

namespace TripWise.Infrastructure.Knowledge;

/// <summary>
/// If <c>Knowledge:IngestOnStartup</c> is on, ingests the documents while the API starts. Runs in the background: the
/// API starts and accepts requests even if Ollama is down or slow; if ingestion fails it is only logged.
/// </summary>
// BackgroundService: the base class that calls ExecuteAsync when the application starts and cancels it on shutdown.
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

        // Switch to the background right away so startup is not held up.
        await Task.Yield();

        try
        {
            // The service is scoped (it uses DbContext); a singleton background service resolves it from a scope it opens itself.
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
            // The application is shutting down.
        }
#pragma warning disable CA1031 // A background job must not bring the application down on any error; the error is logged.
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
