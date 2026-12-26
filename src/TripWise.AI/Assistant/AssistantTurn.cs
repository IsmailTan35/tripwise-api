using TripWise.AI.Assistant.Routing;
using TripWise.AI.Assistant.Tools;
using TripWise.Application.Features.Assistant;
using TripWise.Application.Features.Knowledge;

namespace TripWise.AI.Assistant;

/// <summary>
/// Tek bir kullanıcı mesajının işlenmesi sırasında biriken durum: yapılan model çağrıları, araç çağrıları ve
/// araçların modele verdiği politika parçaları. DI'da "scoped"tır (istek başına bir örnek); araçlar ve ara
/// katmanlar aynı örneğe yazar, <see cref="AssistantService"/> sonunda okuyup kaydeder.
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

    /// <summary>Bu mesajda oluşturulan taslakların onay kartları (kural gereği en fazla bir tane).</summary>
    public IReadOnlyList<AssistantDraftCardDto> Drafts => _drafts;

    /// <summary>
    /// Bu mesajda <c>get_my_reservations</c> kesinleşmiş bir rezervasyon döndürdü. Çıktı denetimi buna bakar: böyle
    /// bir turda "rezervasyonunuz kesinleşmiş" cümlesi uydurma değil, araç sonucunun aktarımıdır.
    /// </summary>
    public bool SawConfirmedReservation { get; set; }

    /// <summary>Bu turda boş koltukları listelenen (en az bir boş koltuğu olan) ilk sefer.</summary>
    public Guid? SeatsListedForTrip { get; set; }

    public void AddDraft(AssistantDraftCardDto draft) => _drafts.Add(draft);

    public IReadOnlyList<ModelCall> ModelCalls => _modelCalls;

    public IReadOnlyList<ToolCall> ToolCalls => _toolCalls;

    /// <summary>Modele verilen parçalar; dizideki sıra + 1, parçanın modele gösterilen numarasıdır.</summary>
    public IReadOnlyList<PolicyChunkHit> Passages => _passages;

    public void Add(ModelCall call) => _modelCalls.Add(call);

    public void Add(ToolCall call) => _toolCalls.Add(call);

    /// <summary>Parçayı kaydeder ve numarasını döner; aynı parça ikinci kez gelirse aynı numarayı alır.</summary>
    /// <summary>Yeni bir politika araması başladığını bildirir; sonraki parçalar bu aramaya yazılır.</summary>
    public void BeginPolicySearch() => _policySearches++;

    /// <summary>
    /// Her politika aramasının en iyi (ilk) parçaları. Model atıf yazmadığında kaynak seçimi bundan yapılır: iki
    /// firma ayrı ayrı arandıysa her aramanın en iyi parçası alınır, yalnızca ilk aramanınkiler değil.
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

/// <summary>Modele yapılan tek çağrı (araç döngüsünün bir turu); <c>AiCallLog</c> satırına dönüşür.</summary>
internal sealed record ModelCall(string Model, int PromptTokens, int CompletionTokens, int LatencyMs, bool Succeeded, string? Error);

/// <param name="CallId">Modelin çağrıya verdiği kimlik; sonucu çağrıyla eşleştirir.</param>
/// <param name="ArgumentsJson">Modelin gönderdiği parametreler (JSON nesnesi).</param>
internal sealed record ToolCall(string CallId, string Name, string ArgumentsJson, ToolOutput Output);
