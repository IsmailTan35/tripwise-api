using System.Globalization;
using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Serilog;
using Serilog.Formatting.Compact;
using TripWise.Api.Common.Telemetry;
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
                // Geliştirirken göze okunaklı tek satır. {TraceId}: satır bir iz içinde yazıldıysa iz kimliği.
                logger.WriteTo.Console(
                    outputTemplate: "[{Timestamp:HH:mm:ss} {Level:u3}] {Message:lj} {Properties:j} {TraceId}{NewLine}{Exception}",
                    formatProvider: CultureInfo.InvariantCulture);
            }
            else
            {
                // Konteynerde satır başına bir JSON nesnesi; günlük toplayıcılar doğrudan ayrıştırır. Serilog, satır
                // yazılırken etkin olan izin (Activity.Current) kimliklerini olaya kendisi ekler; bu biçimleyici onları
                // "@tr" (iz kimliği) ve "@sp" (span kimliği) alanları olarak yazar. Bir izin kimliğiyle günlük aranır,
                // günlükteki kimlikle de iz açılır.
                logger.WriteTo.Console(new RenderedCompactJsonFormatter());
            }
        });

        // OpenTelemetry her zaman bağlıdır. İzler: gelen HTTP istekleri (ASP.NET Core), giden HTTP çağrıları
        // (HttpClient; Ollama), SQL komutları (SqlClient), Redis komutları ve "TripWise" kaynağından açılan kendi
        // izlerimiz (outbox işleme, SMTP gönderimi). Metrikler: ASP.NET Core, HttpClient, çalışma zamanı ve "TripWise"
        // ölçeri (rezervasyon, ödeme, outbox). Dışa aktarım yalnızca OTLP adresi verilmişse açılır; adres yoksa
        // toplanan veri hiçbir yere gönderilmez ve uygulama sessizce çalışır.
        var telemetry = services.AddOpenTelemetry()
            .ConfigureResource(resource => resource.AddService(TripWiseTelemetry.ServiceName))
            .WithTracing(tracing => tracing
                .SetSampler(new ParentBasedSampler(new OrphanClientSpanSampler()))
                .AddSource(TripWiseTelemetry.SourceName)

                // Sağlık denetimleri 10 saniyede bir çağrılır; izlenmezler.
                .AddAspNetCoreInstrumentation(options =>
                    options.Filter = context => !context.Request.Path.StartsWithSegments("/health", StringComparison.OrdinalIgnoreCase))
                .AddHttpClientInstrumentation()

                // EF Core değil SqlClient izlenir: EF'in ürettiği komutlar da ham SQL de (outbox sahiplenme, vektör
                // araması) aynı sürücüden geçer. İkisi birden açılsaydı her sorgu iki kez görünürdü.
                .AddSqlClientInstrumentation()

                // Kayıtlı IConnectionMultiplexer örneğini DI'dan bulur.
                .AddRedisInstrumentation())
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
