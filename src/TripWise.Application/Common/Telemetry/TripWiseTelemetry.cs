using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace TripWise.Application.Common.Telemetry;

/// <summary>
/// OpenTelemetry için ortak kaynaklar. Kendi izini (span) açmak isteyen kod
/// <c>TripWiseTelemetry.ActivitySource.StartActivity("ad")</c> çağırır; sayaç ve histogramlar
/// <see cref="Meter"/> üzerinden üretilir. İkisi de Api katmanında OpenTelemetry'ye kayıtlıdır.
/// </summary>
public static class TripWiseTelemetry
{
    public const string ServiceName = "tripwise-api";
    public const string SourceName = "TripWise";

    public static readonly ActivitySource ActivitySource = new(SourceName);

    public static readonly Meter Meter = new(SourceName);
}
