using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TripWise.Api.Common;
using TripWise.Application.Common.Security;
using TripWise.Application.Features.Knowledge;

namespace TripWise.Api.Controllers;

/// <summary>RAG over the policy documents: ingestion, search and answers with cited sources.</summary>
[Route("api/knowledge")]
[Tags("Knowledge")]
public sealed class KnowledgeController(
    IKnowledgeIngestionService ingestion,
    IPolicySearch search,
    IKnowledgeAnswerService answers) : ApiControllerBase
{
    /// <summary>
    /// Re-ingests the policy documents (docs/policies). Idempotent: a document whose content has not changed is not
    /// re-embedded. The response shows what was done per document.
    /// </summary>
    [HttpPost("ingest")]
    [Authorize(Policy = Policies.AdminOnly)]
    [ProducesResponseType<IngestionReport>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable, "application/problem+json")]
    public async Task<ActionResult<IngestionReport>> Ingest(CancellationToken cancellationToken) =>
        FromResult(await ingestion.IngestAsync(cancellationToken));

    /// <summary>Returns the policy chunks closest to the question (does not generate an answer). For debugging and measurement.</summary>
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
    /// Answers the policy question based on the documents and returns the sources used. If the documents hold no answer,
    /// it returns <c>answered=false</c> and an empty source list; no answer is made up.
    /// </summary>
    [HttpPost("ask")]
    [Authorize(Policy = Policies.Authenticated)]
    [ProducesResponseType<KnowledgeAnswer>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable, "application/problem+json")]
    public async Task<ActionResult<KnowledgeAnswer>> Ask(AskKnowledgeRequest request, CancellationToken cancellationToken) =>
        FromResult(await answers.AskAsync(request, cancellationToken));
}
