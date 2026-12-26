using System.Text.Json;
using TripWise.Application.Common.Results;
using TripWise.Application.Features.Knowledge;
using TripWise.Application.Features.Reservations;

namespace TripWise.Application.Features.Assistant;

/// <summary>
/// Araç çağıran seyahat asistanı. Uygulaması TripWise.AI'dadır (Microsoft Agent Framework); Api katmanı yalnızca
/// bu arayüzü görür. Asistan kullanıcının kimliğiyle çalışır: konuşmalar ve araçlar <c>ICurrentUser</c> ile sınırlıdır.
/// </summary>
public interface IAssistantService
{
    /// <summary>
    /// Kullanıcının mesajını işler: modeli seçer, araç döngüsünü çalıştırır, konuşmayı ve model çağrılarını kaydeder.
    /// Başarısızlıklar: konuşma yok ya da başkasına ait (404), model sunucusu kapalı (503), aynı konuşmaya eşzamanlı
    /// ikinci mesaj (409).
    /// </summary>
    Task<Result<AssistantChatResponse>> ChatAsync(AssistantChatRequest request, CancellationToken cancellationToken);

    /// <summary>Kullanıcının kendi konuşması; başkasının konuşması "yok" gibi görünür (404).</summary>
    Task<Result<AssistantConversationDto>> GetConversationAsync(Guid conversationId, CancellationToken cancellationToken);
}

/// <summary><c>POST /api/assistant/chat</c> gövdesi.</summary>
public sealed class AssistantChatRequest
{
    /// <summary>Süren konuşmanın kimliği; boşsa yeni konuşma açılır ve kimliği yanıtta döner.</summary>
    public Guid? ConversationId { get; set; }

    public string Message { get; set; } = string.Empty;
}

/// <param name="ConversationId">Sonraki mesajda geri gönderilecek konuşma kimliği.</param>
/// <param name="MessageId">Asistan cevabının kimliği.</param>
/// <param name="Answer">Kullanıcıya gösterilecek cevap metni.</param>
/// <param name="ToolCalls">Bu cevabı üretirken yapılan araç çağrıları, sırasıyla.</param>
/// <param name="Sources">Politika cevaplarında dayanılan belge bölümleri; politika aranmadıysa boş.</param>
/// <param name="Routing">Hangi model katmanının neden seçildiği.</param>
/// <param name="Usage">Bu mesaj için yapılan model çağrılarının toplamı.</param>
/// <param name="Guardrails">Devreye giren korumalar (ör. <c>card_data_redacted</c>); hiçbiri girmediyse boş.</param>
/// <param name="Drafts">Bu mesajda oluşturulan taslak rezervasyonların onay kartları; taslak yoksa boş.</param>
public sealed record AssistantChatResponse(
    Guid ConversationId,
    Guid MessageId,
    string Answer,
    IReadOnlyList<AssistantToolCallDto> ToolCalls,
    IReadOnlyList<KnowledgeSource> Sources,
    AssistantRoutingDto Routing,
    AssistantUsageDto Usage,
    IReadOnlyList<string> Guardrails,
    IReadOnlyList<AssistantDraftCardDto> Drafts);

/// <summary>
/// Onay kartı: asistanın oluşturduğu taslak rezervasyonun yapılandırılmış hâli. Arayüz kartı bu alanlardan çizer,
/// cevap metnini ayrıştırmaz. Taslak bilet değildir: kullanıcı <see cref="ConfirmPath"/> adresine yolcu bilgileriyle
/// istek atıp onaylar, sonra <see cref="PaymentPath"/> adresinden öder.
/// </summary>
/// <param name="DraftId">Taslak rezervasyonun kimliği.</param>
/// <param name="Trip">Sefer özeti; zamanlar UTC'dir.</param>
/// <param name="ExpiresAt">Koltukların tutulduğu son an (UTC). Geçince taslak düşer ve koltuklar serbest kalır.</param>
/// <param name="ConfirmPath">Onay isteğinin gönderileceği yol (<c>POST</c>, gövde: yolcular).</param>
/// <param name="PaymentPath">Onaydan sonra ödemenin yapılacağı yol (<c>POST</c>, <c>Idempotency-Key</c> başlığıyla).</param>
public sealed record AssistantDraftCardDto(
    Guid DraftId,
    string Pnr,
    ReservationTripDto Trip,
    IReadOnlyList<AssistantDraftSeatDto> Seats,
    decimal TotalAmount,
    string Currency,
    DateTime ExpiresAt,
    string ConfirmPath,
    string PaymentPath);

public sealed record AssistantDraftSeatDto(int SeatNumber, bool IsWindow, bool IsSingle, decimal Price);

/// <param name="Name">Araç adı (ör. <c>search_trips</c>).</param>
/// <param name="Arguments">Modelin gönderdiği parametreler, olduğu gibi.</param>
/// <param name="Succeeded">Araç sonuç döndürdü mü; parametre hatasında ya da bilinmeyen araçta false.</param>
/// <param name="Summary">Sonucun tek satırlık özeti (ör. "3 sefer bulundu").</param>
// JsonElement: çözümlenmiş ama tipe bağlanmamış JSON değeri (TypeScript'teki "unknown" JSON gibi).
public sealed record AssistantToolCallDto(string Name, JsonElement Arguments, bool Succeeded, string Summary);

/// <param name="Tier"><c>fast</c> ya da <c>strong</c>.</param>
/// <param name="Model">Kullanılan modelin adı.</param>
/// <param name="Reason">Yönlendirme gerekçesi (kural adı ve kısa açıklama).</param>
public sealed record AssistantRoutingDto(string Tier, string Model, string Reason);

/// <param name="ModelCalls">Modele yapılan çağrı sayısı (araç döngüsünün her turu bir çağrıdır).</param>
/// <param name="EstimatedCost">Yapılandırılmış sanal birim fiyatla hesaplanan tahmini maliyet.</param>
public sealed record AssistantUsageDto(int ModelCalls, int PromptTokens, int CompletionTokens, long LatencyMs, decimal EstimatedCost);

public sealed record AssistantConversationDto(
    Guid Id,
    string? Title,
    DateTime CreatedAt,
    DateTime LastMessageAt,
    IReadOnlyList<AssistantMessageDto> Messages);

/// <summary>Konuşmadaki bir kullanıcı ya da asistan mesajı. Araç çağrıları ayrı mesaj değil, asistan mesajının parçasıdır.</summary>
/// <param name="Role"><c>user</c> ya da <c>assistant</c>.</param>
public sealed record AssistantMessageDto(
    Guid Id,
    int Sequence,
    string Role,
    string Content,
    DateTime CreatedAt,
    IReadOnlyList<AssistantToolCallDto> ToolCalls,
    IReadOnlyList<KnowledgeSource> Sources,
    AssistantRoutingDto? Routing,
    IReadOnlyList<string> Guardrails,
    IReadOnlyList<AssistantDraftCardDto> Drafts);
