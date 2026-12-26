using System.Diagnostics;
using OpenTelemetry.Trace;

namespace TripWise.Api.Common.Telemetry;

/// <summary>
/// Sampling rule for root spans: <b>client</b> spans without a parent are dropped, the rest are kept.
/// </summary>
/// <remarks>
/// Background jobs check the database every few seconds for "is there pending work". Since there is no HTTP request
/// above these queries, each would become a standalone single-line trace and flood the trace list. SQL, Redis and
/// SMTP calls made while a request or an outbox message is being processed are attached to a parent span and are kept.
/// Used together with <see cref="ParentBasedSampler"/>: if there is a parent span, its decision applies.
/// </remarks>
internal sealed class OrphanClientSpanSampler : Sampler
{
    public override SamplingResult ShouldSample(in SamplingParameters samplingParameters) =>
        new(samplingParameters.Kind == ActivityKind.Client ? SamplingDecision.Drop : SamplingDecision.RecordAndSample);
}
