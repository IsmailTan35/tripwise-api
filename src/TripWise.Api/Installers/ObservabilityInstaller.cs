using System.Globalization;
using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Serilog;
using Serilog.Formatting.Compact;
using TripWise.Application.Common.DependencyInjection;
using TripWise.Application.Common.Telemetry;

namespace TripWise.Api.Installers;

/// <summary>Günlükleme (Serilog) ve OpenTelemetry (iz + metrik).</summary>
internal sealed class ObservabilityInstaller : IServiceInstaller
{
    public const string LogFormatKey = "Log:Format";
    public const string OtlpEndpointKey = "OTEL_EXPORTER_OTLP_ENDPOINT";

    public void Install(IServiceCollection services, IConfiguration configuration)
    {
        // Serilog, .NET'in ILogger altyapısının arkasına geçer; kod ILogger<T> kullanmaya devam eder.
        // Yapılandırılmış günlük: mesaj şablonundaki {Alan} değerleri ayrı alanlar olarak saklanır, metne gömülmez.
        services.AddSerilog((provider, logger) =>
        {
            var config = provider.GetRequiredService<IConfiguration>();

            logger
                .ReadFrom.Configuration(config)
                .ReadFrom.Services(provider)
                .Enrich.FromLogContext()
                .Enrich.WithProperty("Application", TripWiseTelemetry.ServiceName);

            if (string.Equals(config[LogFormatKey], "text", StringComparison.OrdinalIgnoreCase))
            {
                // Geliştirirken göze okunaklı tek satır.
                logger.WriteTo.Console(
                    outputTemplate: "[{Timestamp:HH:mm:ss} {Level:u3}] {Message:lj} {Properties:j}{NewLine}{Exception}",
                    formatProvider: CultureInfo.InvariantCulture);
            }
            else
            {
                // Konteynerde satır başına bir JSON nesnesi; günlük toplayıcılar doğrudan ayrıştırır.
                logger.WriteTo.Console(new RenderedCompactJsonFormatter());
            }
        });

        // OpenTelemetry her zaman bağlıdır: ASP.NET Core, HttpClient ve çalışma zamanı ölçümleri ile "TripWise"
        // kaynağından açılan izler toplanır. Dışa aktarım yalnızca OTLP adresi verilmişse açılır; adres yoksa
        // toplanan veri hiçbir yere gönderilmez ve uygulama sessizce çalışır.
        var telemetry = services.AddOpenTelemetry()
            .ConfigureResource(resource => resource.AddService(TripWiseTelemetry.ServiceName))
            .WithTracing(tracing => tracing
                .AddSource(TripWiseTelemetry.SourceName)
                .AddAspNetCoreInstrumentation()
                .AddHttpClientInstrumentation())
            .WithMetrics(metrics => metrics
                .AddMeter(TripWiseTelemetry.SourceName)
                .AddAspNetCoreInstrumentation()
                .AddHttpClientInstrumentation()
                .AddRuntimeInstrumentation());

        if (!string.IsNullOrWhiteSpace(configuration[OtlpEndpointKey]))
        {
            telemetry.UseOtlpExporter();
        }
    }
}
