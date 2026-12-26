using TripWise.AI.Assistant.Routing;

namespace TripWise.AI.Assistant;

/// <summary>
/// The "Assistant" configuration section. Can be overridden with environment variables (e.g. <c>Assistant__Strong__Model=qwen3:8b</c>, <c>Assistant__Strong__Think=false</c>).
/// The models were chosen by measurement (docs/interview/09-tool-calling-assistant.md); both must have the "tools" capability
/// in Ollama (<c>ollama show &lt;model&gt;</c>), otherwise the server rejects a request with tools.
/// </summary>
public sealed class AssistantOptions
{
    public const string SectionName = "Assistant";

    /// <summary>
    /// Simple requests: thinking step off, the answer arrives in about 2 seconds. In the measurement the same model gave the best
    /// result for both tiers; what separates the tiers is the thinking step. Since a single model stays loaded, the shared GPU
    /// does not pay for the memory of two separate models (or the model swap delay).
    /// </summary>
    public TierOptions Fast { get; set; } = new()
    {
        Model = "bonsai-2:9b",
        InputPer1K = 0.0005m,
        OutputPer1K = 0.0015m,
    };

    /// <summary>
    /// Multi-step and risky requests: same model, thinking step on (about 3.1 GB when loaded). In the measurement only this
    /// setting reliably built the tool chain (trip first, then seat) and the filters correctly; the price is
    /// 2-3x latency. Since thinking tokens also count as output, the limit is higher.
    /// </summary>
    public TierOptions Strong { get; set; } = new()
    {
        Model = "bonsai-2:9b",
        Think = true,
        MaxOutputTokens = 2000,
        InputPer1K = 0.0030m,
        OutputPer1K = 0.0090m,
    };

    /// <summary>
    /// How long the model stays in GPU memory after a request (Ollama <c>keep_alive</c>). Kept short because the server and
    /// the 12 GB card are shared with another project.
    /// </summary>
    public string KeepAlive { get; set; } = "2m";

    /// <summary>
    /// Context window (Ollama <c>num_ctx</c>). Ollama's default is too small for system prompt + tool schemas + tool
    /// results; the overflow is silently truncated and the model "forgets" the rules.
    /// </summary>
    public int ContextTokens { get; set; } = 8192;

    /// <summary>
    /// Upper limit of the tool loop: for one user message the model can call tools for at most this many rounds. When the
    /// limit is reached the model is called one last time, without tools, and has to answer with what it has.
    /// </summary>
    public int MaxToolIterations { get; set; } = 6;

    /// <summary>Limit on the total tool calls run for one user message (a single round can contain multiple calls).</summary>
    public int MaxToolCalls { get; set; } = 10;

    /// <summary>History read back to the model: how many of the latest user turns.</summary>
    public int HistoryTurns { get; set; } = 6;

    /// <summary>Number of chunks the <c>search_policies</c> tool gives the model (fewer than the search's TopK so as not to fill the context).</summary>
    public int PolicyPassages { get; set; } = 4;

    /// <summary>Maximum number of trips the <c>search_trips</c> tool gives the model.</summary>
    public int MaxTripsPerSearch { get; set; } = 15;

    public TierOptions For(ModelTier tier) => tier == ModelTier.Strong ? Strong : Fast;
}

/// <summary>Settings of one model tier.</summary>
public sealed class TierOptions
{
    public string Model { get; set; } = string.Empty;

    /// <summary>
    /// The thinking step in reasoning models (Ollama <c>think</c>). If the model does not support turning thinking off
    /// it must be on: when off, the reasoning leaks into the answer text (measurement: interview note).
    /// </summary>
    public bool Think { get; set; }

    /// <summary>Maximum tokens generated in a single model call; if thinking is on, thinking tokens are included as well.</summary>
    public int MaxOutputTokens { get; set; } = 700;

    /// <summary>
    /// Local models are free; the cost is computed with a notional unit price (per 1000 tokens) to compare what
    /// would be paid after a move to a cloud model.
    /// </summary>
    public decimal InputPer1K { get; set; }

    public decimal OutputPer1K { get; set; }

    public decimal EstimateCost(int promptTokens, int completionTokens) =>
        (promptTokens * InputPer1K / 1000m) + (completionTokens * OutputPer1K / 1000m);
}
