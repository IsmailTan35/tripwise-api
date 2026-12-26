using TripWise.Application.Common.Results;

namespace TripWise.Application.Features.Knowledge;

/// <summary>Soruya, bulunan politika parçalarına dayanarak cevap üretir (RAG). Uygulaması TripWise.AI'dadır.</summary>
public interface IKnowledgeAnswerService
{
    Task<Result<KnowledgeAnswer>> AskAsync(AskKnowledgeRequest request, CancellationToken cancellationToken);
}

/// <summary><c>POST /api/knowledge/ask</c> gövdesi.</summary>
public sealed class AskKnowledgeRequest
{
    public string Question { get; set; } = string.Empty;

    /// <summary>İsteğe bağlı firma slug'ı: <c>poyraz</c>, <c>ege-yildizi</c>, <c>bozkir</c>.</summary>
    public string? Company { get; set; }
}

/// <param name="Answer">Cevap metni; <see cref="Answered"/> false ise bilginin belgelerde olmadığını söyleyen metin.</param>
/// <param name="Answered">Derlemde cevap bulundu mu. False ise <see cref="Sources"/> boştur.</param>
/// <param name="Sources">Cevabın dayandığı bölümler (yinelenenler ayıklanmış).</param>
/// <param name="Diagnostics">Ölçüm ve hata ayıklama için: benzerlik, model, süreler.</param>
public sealed record KnowledgeAnswer(
    string Answer,
    bool Answered,
    IReadOnlyList<KnowledgeSource> Sources,
    KnowledgeAnswerDiagnostics Diagnostics);

public sealed record KnowledgeSource(string FileName, string DocumentTitle, string Section, string Company);

/// <param name="RefusedBy">Cevap verilmediyse hangi kapı durdurdu: <c>threshold</c> (benzerlik eşiği) ya da <c>model</c> (istem kuralı).</param>
public sealed record KnowledgeAnswerDiagnostics(
    double? BestSimilarity,
    int RetrievedChunks,
    string? Model,
    long EmbeddingMs,
    long SearchMs,
    long GenerationMs,
    string? RefusedBy);
