using System.Text.Json.Nodes;
using Microsoft.Extensions.Options;
using TripWise.Application.Common.Results;
using TripWise.Application.Features.Knowledge;

namespace TripWise.AI.Assistant.Tools;

/// <summary>
/// <c>search_policies</c>: searches the policy documents (the "retrieval" half of RAG, <see cref="IPolicySearch"/>). This tool does not
/// produce the answer; it gives the chunks to the model numbered, the model writes the answer and states the numbers it used.
/// </summary>
internal sealed class SearchPoliciesTool(
    IPolicySearch search,
    CatalogLookup catalog,
    AssistantTurn turn,
    IOptions<AssistantOptions> options) : AssistantTool
{
    public const string ToolName = "search_policies";

    private const int MinQuestionLength = 3;
    private const int MaxQuestionLength = 500;

    public override string Name => ToolName;

    public override string Description =>
        "Firma ve platform kurallarını (iade, iptal, bagaj, evcil hayvan, çocuk yolcu, ödeme, rezervasyon süresi) " +
        "politika belgelerinde arar; ilgili parçaları kaynaklarıyla döner.";

    protected override string SchemaJson =>
        """
        {
          "type": "object",
          "properties": {
            "question": { "type": "string", "description": "Aranacak soru, kullanıcının sözleriyle ve bütün alt sorularıyla (ör. ücretsiz hak ve aşım ücreti birlikte)" },
            "company": {
              "type": "string",
              "enum": ["poyraz", "ege-yildizi", "bozkir"],
              "description": "İsteğe bağlı. Soru tek bir firmayı anıyorsa o firma: poyraz (Poyraz Turizm), ege-yildizi (Ege Yıldızı), bozkir (Bozkır Ekspres). İki firma karşılaştırılıyorsa her firma için ayrı çağır."
            }
          },
          "required": ["question"]
        }
        """;

    public override async Task<ToolOutput> ExecuteAsync(ToolArguments arguments, CancellationToken cancellationToken)
    {
        var question = arguments.GetString("question");

        if (question is null || question.Length < MinQuestionLength)
        {
            return ToolOutput.Error("question zorunludur: kullanıcının sorusunu yaz.");
        }

        if (question.Length > MaxQuestionLength)
        {
            question = question[..MaxQuestionLength];
        }

        string? company = null;

        if (arguments.GetString("company") is { } companyText)
        {
            company = await catalog.ResolveCompanyAsync(companyText, cancellationToken);

            if (company is null)
            {
                return ToolOutput.Error($"Bilinmeyen firma: '{companyText}'. Geçerli değerler: {await catalog.DescribeCompaniesAsync(cancellationToken)}. Firma belli değilse company gönderme.");
            }
        }

        var result = await search.SearchAsync(new PolicySearchQuery(question, company, options.Value.PolicyPassages), cancellationToken);

        if (result.IsFailure)
        {
            // If the model server (embedding) is down the assistant should say the search could not be done instead of making things up.
            return result.Error.Type == ErrorType.Unavailable
                ? ToolOutput.Error("Politika araması şu an yapılamıyor. Kullanıcıya biraz sonra yeniden denemesini söyle; kural uydurma.", "Politika araması yapılamadı")
                : ToolOutput.Error(result.Error.Message);
        }

        var found = result.Value;

        // If the similarity threshold is not met the chunks are not given to the model at all: seeing unrelated chunks pushes a small model to make things up.
        if (!found.IsAnswerable || found.Hits.Count == 0)
        {
            var empty = new JsonObject
            {
                ["found"] = false,
                ["message"] = "Bu konuda politika belgelerinde bilgi bulunamadı. Kullanıcıya bu bilginin elindeki belgelerde olmadığını söyle; tahmin yürütme.",
            };

            return ToolOutput.Ok(empty, "İlgili politika bulunamadı");
        }

        var passages = new JsonArray();

        turn.BeginPolicySearch();

        foreach (var hit in found.Hits)
        {
            passages.Add(new JsonObject
            {
                // The number is unique throughout the turn (if two searches are made the second continues where the first left off); in its answer
                // the model cites this number with [n].
                ["n"] = turn.RegisterPassage(hit),
                ["company"] = hit.Company,
                ["document"] = hit.DocumentTitle,
                ["file"] = hit.FileName,
                ["section"] = hit.Section,
                ["content"] = hit.Content,
            });
        }

        var payload = new JsonObject
        {
            ["found"] = true,
            ["note"] = "Yalnızca bu parçalarda yazanı kullan. Soru bu parçalarda cevaplanmıyorsa bilginin belgelerde olmadığını söyle.",
            ["passages"] = passages,
        };

        return ToolOutput.Ok(payload, $"{found.Hits.Count} politika parçası bulundu");
    }
}
