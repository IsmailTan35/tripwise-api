using TripWise.Application.Common.Results;

namespace TripWise.Application.Features.Assistant;

public static class AssistantErrors
{
    /// <summary>Konuşma yok ya da başka kullanıcıya ait. İkisi aynı yanıtı verir: var olduğu bilgisi de sızmaz.</summary>
    public static AppError ConversationNotFound(Guid id) =>
        AppError.NotFound("assistant.conversation_not_found", $"Konuşma bulunamadı: {id}");

    /// <summary>Taslak yok, başka kullanıcıya ait ya da asistan tarafından oluşturulmamış; üçü de aynı 404.</summary>
    public static AppError DraftNotFound(Guid id) =>
        AppError.NotFound("assistant.draft_not_found", $"Asistan taslağı bulunamadı: {id}");

    /// <summary>Model sunucusuna ulaşılamadı → 503.</summary>
    public static AppError AiUnavailable() => AppError.Unavailable(
        "assistant.ai_unavailable",
        "Asistana şu an ulaşılamıyor. Lütfen biraz sonra yeniden deneyin.");

    /// <summary>Aynı konuşmaya aynı anda iki mesaj gönderildi; mesaj sırası tekildir → 409.</summary>
    public static AppError ConversationBusy() => AppError.Conflict(
        "assistant.conversation_busy",
        "Bu konuşmada işlenen başka bir mesaj var. Cevabı bekleyip yeniden deneyin.");
}
