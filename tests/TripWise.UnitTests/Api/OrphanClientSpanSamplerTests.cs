using System.Diagnostics;
using OpenTelemetry.Trace;
using TripWise.Api.Common.Telemetry;

namespace TripWise.UnitTests.Api;

public sealed class OrphanClientSpanSamplerTests
{
    [Theory]
    [InlineData(ActivityKind.Client, SamplingDecision.Drop)]
    [InlineData(ActivityKind.Server, SamplingDecision.RecordAndSample)]
    [InlineData(ActivityKind.Consumer, SamplingDecision.RecordAndSample)]
    [InlineData(ActivityKind.Internal, SamplingDecision.RecordAndSample)]
    public void Root_client_spans_are_dropped_and_everything_else_is_kept(ActivityKind kind, SamplingDecision expected)
    {
        var parameters = new SamplingParameters(default, ActivityTraceId.CreateRandom(), "span", kind);

        Assert.Equal(expected, new OrphanClientSpanSampler().ShouldSample(parameters).Decision);
    }

    [Fact]
    public void Client_span_under_a_sampled_parent_is_kept()
    {
        // If there is a parent trace the decision is its own: the SQL and Redis calls within the request stay in the trace.
        var sampler = new ParentBasedSampler(new OrphanClientSpanSampler());
        var parent = new ActivityContext(ActivityTraceId.CreateRandom(), ActivitySpanId.CreateRandom(), ActivityTraceFlags.Recorded);

        var decision = sampler.ShouldSample(new SamplingParameters(parent, parent.TraceId, "SELECT", ActivityKind.Client)).Decision;

        Assert.Equal(SamplingDecision.RecordAndSample, decision);
    }
}
