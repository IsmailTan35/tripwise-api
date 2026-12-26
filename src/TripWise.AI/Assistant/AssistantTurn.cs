using TripWise.AI.Assistant.Routing;
using TripWise.AI.Assistant.Tools;
using TripWise.Application.Features.Assistant;
using TripWise.Application.Features.Knowledge;

namespace TripWise.AI.Assistant;

/// <summary>
/// State accumulated while a single user message is processed: the model calls made, the tool calls and
/// the policy chunks the tools gave the model. It is "scoped" in DI (one instance per request); tools and
/// middleware write to the same instance, and <see cref="AssistantService"/> reads and persists it at the end.
/// </summary>
internal sealed class AssistantTurn
{
    private readonly List<ModelCall> _modelCalls = [];
    private readonly List<ToolCall> _toolCalls = [];
    private readonly List<PolicyChunkHit> _passages = [];
    private readonly List<int> _passageSearches = [];
    private int _policySearches;

    private readonly List<AssistantDraftCardDto> _drafts = [];

    public RoutingDecision? Routing { get; set; }

    /// <summary>Confirmation cards of the drafts created in this message (at most one, by rule).</summary>
    public IReadOnlyList<AssistantDraftCardDto> Drafts => _drafts;

    /// <summary>
    /// In this message <c>get_my_reservations</c> returned a confirmed reservation. The output check looks at this: in such
    /// a turn the sentence "rezervasyonunuz kesinleşmiş" is not a fabrication but a relay of the tool result.
    /// </summary>
    public bool SawConfirmedReservation { get; set; }

    /// <summary>The first trip whose free seats were listed in this turn (having at least one free seat).</summary>
    public Guid? SeatsListedForTrip { get; set; }

    public void AddDraft(AssistantDraftCardDto draft) => _drafts.Add(draft);

    public IReadOnlyList<ModelCall> ModelCalls => _modelCalls;

    public IReadOnlyList<ToolCall> ToolCalls => _toolCalls;

    /// <summary>Chunks given to the model; index in the list + 1 is the chunk's number as shown to the model.</summary>
    public IReadOnlyList<PolicyChunkHit> Passages => _passages;

    public void Add(ModelCall call) => _modelCalls.Add(call);

    public void Add(ToolCall call) => _toolCalls.Add(call);

    /// <summary>Registers the chunk and returns its number; if the same chunk arrives a second time it gets the same number.</summary>
    /// <summary>Signals that a new policy search has started; subsequent chunks are recorded under this search.</summary>
    public void BeginPolicySearch() => _policySearches++;

    /// <summary>
    /// The top (first) chunks of each policy search. When the model writes no citation, sources are chosen from this: if two
    /// companies were searched separately, the top chunk of each search is taken, not only those of the first search.
    /// </summary>
    public IReadOnlyList<PolicyChunkHit> TopPassagesPerSearch(int perSearch) =>
        [.. _passages
            .Select((hit, index) => (Hit: hit, Search: _passageSearches[index]))
            .GroupBy(entry => entry.Search)
            .SelectMany(group => group.Take(perSearch).Select(entry => entry.Hit))];

    public int PolicySearchCount => _passageSearches.Distinct().Count();

    public int RegisterPassage(PolicyChunkHit hit)
    {
        var index = _passages.FindIndex(p => p.FileName == hit.FileName && p.Section == hit.Section && p.Content == hit.Content);

        if (index >= 0)
        {
            return index + 1;
        }

        _passages.Add(hit);
        _passageSearches.Add(_policySearches);
        return _passages.Count;
    }
}

/// <summary>A single call to the model (one round of the tool loop); becomes an <c>AiCallLog</c> row.</summary>
internal sealed record ModelCall(string Model, int PromptTokens, int CompletionTokens, int LatencyMs, bool Succeeded, string? Error);

/// <param name="CallId">The id the model assigned to the call; matches the result to the call.</param>
/// <param name="ArgumentsJson">The parameters sent by the model (JSON object).</param>
internal sealed record ToolCall(string CallId, string Name, string ArgumentsJson, ToolOutput Output);
