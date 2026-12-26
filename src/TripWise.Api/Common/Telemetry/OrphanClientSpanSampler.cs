using System.Diagnostics;
using OpenTelemetry.Trace;

namespace TripWise.Api.Common.Telemetry;

/// <summary>
/// Kök izler için örnekleme kuralı: üst izi olmayan <b>istemci</b> izleri (span) atılır, diğerleri tutulur.
/// </summary>
/// <remarks>
/// Arka plan işleri birkaç saniyede bir "bekleyen iş var mı" diye veritabanına bakar. Bu sorguların üstünde bir
/// HTTP isteği olmadığı için her biri tek başına, tek satırlık bir iz olurdu ve iz listesini doldururdu. Bir istek
/// ya da outbox mesajı işlenirken yapılan SQL, Redis ve SMTP çağrıları ise üst ize bağlıdır ve tutulur.
/// <see cref="ParentBasedSampler"/> ile birlikte kullanılır: üst iz varsa onun kararı geçerlidir.
/// </remarks>
internal sealed class OrphanClientSpanSampler : Sampler
{
    public override SamplingResult ShouldSample(in SamplingParameters samplingParameters) =>
        new(samplingParameters.Kind == ActivityKind.Client ? SamplingDecision.Drop : SamplingDecision.RecordAndSample);
}
