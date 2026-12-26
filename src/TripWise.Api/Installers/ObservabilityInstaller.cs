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

/// <summary>Logging (Serilog) and OpenTelemetry (traces + metrics).</summary>
internal sealed class ObservabilityInstaller : IServiceInstaller
{
    public const string LogFormatKey = "Log:Format";
    public const string OtlpEndpointKey = "OTEL_EXPORTER_OTLP_ENDPOINT";

    public void Install(IServiceCollection services, IConfiguration configuration)
    {
        // Serilog sits behind .NET's ILogger infrastructure; the code keeps using ILogger<T>.
        // Structured logging: the {Field} values in the message template are stored as separate fields, not embedded in the text.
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
                // A human-readable single line during development. {TraceId}: the trace id, if the line was written inside a trace.
                logger.WriteTo.Console(
                    outputTemplate: "[{Timestamp:HH:mm:ss} {Level:u3}] {Message:lj} {Properties:j} {TraceId}{NewLine}{Exception}",
                    formatProvider: CultureInfo.InvariantCulture);
            }
            else
            {
                // In a container, one JSON object per line; log collectors parse it directly. Serilog itself adds the ids
                // of the trace active when the line is written (Activity.Current) to the event; this formatter writes them
                // as the "@tr" (trace id) and "@sp" (span id) fields. Logs can be searched by a trace's id,
                // and a trace can be opened from the id in a log.
                logger.WriteTo.Console(new RenderedCompactJsonFormatter());
            }
        });

        // OpenTelemetry is always wired up. Traces: incoming HTTP requests (ASP.NET Core), outgoing HTTP calls
        // (HttpClient; Ollama), SQL commands (SqlClient), Redis commands and our own spans started from the "TripWise"
        // source (outbox processing, SMTP sending). Metrics: ASP.NET Core, HttpClient, the runtime and the "TripWise"
        // meter (reservation, payment, outbox). Export is enabled only if an OTLP endpoint is given; without one
        // the collected data is sent nowhere and the application runs silently.
        var telemetry = services.AddOpenTelemetry()
            .ConfigureResource(resource => resource.AddService(TripWiseTelemetry.ServiceName))
            .WithTracing(tracing => tracing
                .SetSampler(new ParentBasedSampler(new OrphanClientSpanSampler()))
                .AddSource(TripWiseTelemetry.SourceName)

                // Health checks are called every 10 seconds; they are not traced.
                .AddAspNetCoreInstrumentation(options =>
                    options.Filter = context => !context.Request.Path.StartsWithSegments("/health", StringComparison.OrdinalIgnoreCase))
                .AddHttpClientInstrumentation()

                // SqlClient is instrumented, not EF Core: both the commands EF generates and raw SQL (outbox claiming,
                // vector search) go through the same driver. If both were enabled, every query would show up twice.
                .AddSqlClientInstrumentation()

                // Finds the registered IConnectionMultiplexer instance from DI.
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
