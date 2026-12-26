using System.Diagnostics;
using System.Diagnostics.Metrics;
using Microsoft.Extensions.AI;
using TripWise.Application.Common.Telemetry;

namespace TripWise.AI.Assistant;

/// <summary>
/// Middleware sitting right in front of the chat client: measures EVERY call to the model (each round of the tool loop).
/// Because it sits below the function-invoking layer, a single user message produces multiple records; cost and
/// latency can be seen round by round. Records accumulate in <see cref="AssistantTurn"/> and are also written to OpenTelemetry metrics.
/// </summary>
// DelegatingChatClient: the middleware base of Microsoft.Extensions.AI; forwards the call to the inner client (like
// next() in Express middleware).
internal sealed class AiCallRecorder(IChatClient inner, AssistantTurn turn, string tier, string fallbackModel) : DelegatingChatClient(inner)
{
    private static readonly Counter<long> Calls = TripWiseTelemetry.Meter.CreateCounter<long>(
        "tripwise.ai.calls", description: "Sohbet modeline yapılan çağrı sayısı");

    private static readonly Counter<long> Tokens = TripWiseTelemetry.Meter.CreateCounter<long>(
        "tripwise.ai.tokens", unit: "{token}", description: "Model çağrılarında harcanan belirteç sayısı");

    private static readonly Histogram<double> Duration = TripWiseTelemetry.Meter.CreateHistogram<double>(
        "tripwise.ai.call.duration", unit: "ms", description: "Tek model çağrısının süresi");

    public override async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var model = options?.ModelId ?? fallbackModel;
        var started = Stopwatch.GetTimestamp();

        using var activity = TripWiseTelemetry.ActivitySource.StartActivity("assistant.model_call");
        activity?.SetTag("ai.model", model);
        activity?.SetTag("ai.tier", tier);

        try
        {
            var response = await base.GetResponseAsync(messages, options, cancellationToken);
            var elapsed = Stopwatch.GetElapsedTime(started).TotalMilliseconds;

            // Ollama returns token counts in the response (prompt_eval_count, eval_count); the client carries them into Usage.
            var promptTokens = (int)(response.Usage?.InputTokenCount ?? 0);
            var completionTokens = (int)(response.Usage?.OutputTokenCount ?? 0);

            turn.Add(new ModelCall(response.ModelId ?? model, promptTokens, completionTokens, (int)elapsed, Succeeded: true, Error: null));
            Record(model, "ok", elapsed, promptTokens, completionTokens);
            return response;
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            var elapsed = Stopwatch.GetElapsedTime(started).TotalMilliseconds;

            turn.Add(new ModelCall(model, 0, 0, (int)elapsed, Succeeded: false, Error: exception.Message));
            Record(model, "error", elapsed, 0, 0);
            throw;
        }
    }

    private void Record(string model, string outcome, double elapsedMs, int promptTokens, int completionTokens)
    {
        // TagList: metric dimensions (breakdown by model and tier in Grafana).
        var tags = new TagList { { "model", model }, { "tier", tier }, { "outcome", outcome } };

        Calls.Add(1, tags);
        Duration.Record(elapsedMs, tags);
        Tokens.Add(promptTokens, new TagList { { "model", model }, { "tier", tier }, { "kind", "prompt" } });
        Tokens.Add(completionTokens, new TagList { { "model", model }, { "tier", tier }, { "kind", "completion" } });
    }
}
