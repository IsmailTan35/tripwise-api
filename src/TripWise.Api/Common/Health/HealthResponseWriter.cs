using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace TripWise.Api.Common.Health;

internal static class HealthResponseWriter
{
    /// <summary>Writes the health report as JSON: overall status and, per check, status, duration and description.</summary>
    public static Task WriteAsync(HttpContext context, HealthReport report)
    {
        var payload = new
        {
            status = report.Status.ToString(),
            durationMs = Math.Round(report.TotalDuration.TotalMilliseconds, 1),
            checks = report.Entries.ToDictionary(
                entry => entry.Key,
                entry => new
                {
                    status = entry.Value.Status.ToString(),
                    durationMs = Math.Round(entry.Value.Duration.TotalMilliseconds, 1),
                    description = entry.Value.Description,
                }),
        };

        return context.Response.WriteAsJsonAsync(payload, context.RequestAborted);
    }
}
