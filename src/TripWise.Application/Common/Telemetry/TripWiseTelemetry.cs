using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace TripWise.Application.Common.Telemetry;

/// <summary>
/// Shared sources for OpenTelemetry. Code that wants to open its own span calls
/// <c>TripWiseTelemetry.ActivitySource.StartActivity("name")</c>; counters and histograms
/// are created through <see cref="Meter"/>. Both are registered with OpenTelemetry in the Api layer.
/// </summary>
public static class TripWiseTelemetry
{
    public const string ServiceName = "tripwise-api";
    public const string SourceName = "TripWise";

    public static readonly ActivitySource ActivitySource = new(SourceName);

    public static readonly Meter Meter = new(SourceName);
}
