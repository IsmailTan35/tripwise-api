using TripWise.Application.Common.Results;

namespace TripWise.Application.Features.Knowledge;

public static class KnowledgeErrors
{
    /// <summary>The model server could not be reached → 503. The client can retry after a while.</summary>
    public static AppError AiUnavailable() => AppError.Unavailable(
        "knowledge.ai_unavailable",
        "Yapay zekâ servisine şu an ulaşılamıyor. Lütfen biraz sonra yeniden deneyin.");

    public static AppError UnknownCompany(string company) => AppError.Validation(
        "knowledge.unknown_company",
        $"Bilinmeyen firma: {company}");

    public static AppError IngestionInProgress() => AppError.Conflict(
        "knowledge.ingestion_in_progress",
        "Başka bir içe aktarma işlemi sürüyor.");

    public static AppError PoliciesNotFound(string path) => AppError.Failure(
        "knowledge.policies_not_found",
        $"Politika belgeleri klasörü bulunamadı ya da boş: {path}");

    public static AppError InvalidDocument(string fileName, string reason) => AppError.Validation(
        "knowledge.invalid_document",
        $"{fileName}: {reason}");

    public static AppError InvalidModelReply() => AppError.Unavailable(
        "knowledge.invalid_model_reply",
        "Model beklenen biçimde cevap üretemedi. Lütfen yeniden deneyin.");
}
