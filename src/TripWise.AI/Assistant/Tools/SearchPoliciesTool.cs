using System.Text.Json.Nodes;
using Microsoft.Extensions.Options;
using TripWise.Application.Common.Results;
using TripWise.Application.Features.Knowledge;

namespace TripWise.AI.Assistant.Tools;

/// <summary>
/// <c>search_policies</c>: politika belgelerinde arar (RAG'in "bulma" yarısı, <see cref="IPolicySearch"/>). Cevabı
/// bu araç üretmez; parçaları numaralı olarak modele verir, cevabı model yazar ve kullandığı numaraları belirtir.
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
            // Model sunucusu (gömme) kapalıysa asistan uydurmak yerine aramanın yapılamadığını söylemeli.
            return result.Error.Type == ErrorType.Unavailable
                ? ToolOutput.Error("Politika araması şu an yapılamıyor. Kullanıcıya biraz sonra yeniden denemesini söyle; kural uydurma.", "Politika araması yapılamadı")
                : ToolOutput.Error(result.Error.Message);
        }

        var found = result.Value;

        // Benzerlik eşiği geçilmediyse parçalar modele hiç verilmez: ilgisiz parça görmek küçük modeli uydurmaya iter.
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
                // Numara tur boyunca tekildir (iki arama yapılırsa ikinci arama kaldığı yerden sürer); model cevabında
                // [n] ile bu numaraya atıf yapar.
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
