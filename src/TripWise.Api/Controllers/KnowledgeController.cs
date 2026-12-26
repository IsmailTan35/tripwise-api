using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TripWise.Api.Common;
using TripWise.Application.Common.Security;
using TripWise.Application.Features.Knowledge;

namespace TripWise.Api.Controllers;

/// <summary>Politika belgeleri üzerinde RAG: içe aktarma, arama ve kaynak gösteren cevap.</summary>
[Route("api/knowledge")]
[Tags("Knowledge")]
public sealed class KnowledgeController(
    IKnowledgeIngestionService ingestion,
    IPolicySearch search,
    IKnowledgeAnswerService answers) : ApiControllerBase
{
    /// <summary>
    /// Politika belgelerini (docs/policies) yeniden içe aktarır. İdempotenttir: içeriği değişmeyen belge yeniden
    /// gömülmez. Yanıt, belge başına ne yapıldığını gösterir.
    /// </summary>
    [HttpPost("ingest")]
    [Authorize(Policy = Policies.AdminOnly)]
    [ProducesResponseType<IngestionReport>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable, "application/problem+json")]
    public async Task<ActionResult<IngestionReport>> Ingest(CancellationToken cancellationToken) =>
        FromResult(await ingestion.IngestAsync(cancellationToken));

    /// <summary>Soruya en yakın politika parçalarını döner (cevap üretmez). Hata ayıklama ve ölçüm içindir.</summary>
    [HttpPost("search")]
    [Authorize(Policy = Policies.Authenticated)]
    [ProducesResponseType<PolicySearchResult>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable, "application/problem+json")]
    public async Task<ActionResult<PolicySearchResult>> Search(SearchKnowledgeRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return FromResult(await search.SearchAsync(new PolicySearchQuery(request.Question, request.Company, request.TopK), cancellationToken));
    }

    /// <summary>
    /// Politika sorusunu belgelere dayanarak cevaplar ve kullanılan kaynakları döner. Belgelerde cevap yoksa
    /// <c>answered=false</c> ve boş kaynak listesi döner; cevap uydurulmaz.
    /// </summary>
    [HttpPost("ask")]
    [Authorize(Policy = Policies.Authenticated)]
    [ProducesResponseType<KnowledgeAnswer>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable, "application/problem+json")]
    public async Task<ActionResult<KnowledgeAnswer>> Ask(AskKnowledgeRequest request, CancellationToken cancellationToken) =>
        FromResult(await answers.AskAsync(request, cancellationToken));
}
