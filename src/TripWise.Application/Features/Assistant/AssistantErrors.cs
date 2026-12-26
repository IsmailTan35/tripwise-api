using TripWise.Application.Common.Results;

namespace TripWise.Application.Features.Assistant;

public static class AssistantErrors
{
    /// <summary>The conversation does not exist or belongs to another user. Both give the same response: its existence does not leak either.</summary>
    public static AppError ConversationNotFound(Guid id) =>
        AppError.NotFound("assistant.conversation_not_found", $"Konuşma bulunamadı: {id}");

    /// <summary>The draft does not exist, belongs to another user, or was not created by the assistant; all three give the same 404.</summary>
    public static AppError DraftNotFound(Guid id) =>
        AppError.NotFound("assistant.draft_not_found", $"Asistan taslağı bulunamadı: {id}");

    /// <summary>The model server could not be reached → 503.</summary>
    public static AppError AiUnavailable() => AppError.Unavailable(
        "assistant.ai_unavailable",
        "Asistana şu an ulaşılamıyor. Lütfen biraz sonra yeniden deneyin.");

    /// <summary>Two messages were sent to the same conversation at once; the message sequence is unique → 409.</summary>
    public static AppError ConversationBusy() => AppError.Conflict(
        "assistant.conversation_busy",
        "Bu konuşmada işlenen başka bir mesaj var. Cevabı bekleyip yeniden deneyin.");
}
