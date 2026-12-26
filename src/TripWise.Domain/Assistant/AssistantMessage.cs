using TripWise.Domain.Common;

namespace TripWise.Domain.Assistant;

/// <summary>Sohbetteki tek mesaj: kullanıcı, asistan ya da araç sonucu.</summary>
public sealed class AssistantMessage : Entity
{
    public Guid ConversationId { get; set; }

    /// <summary>Sohbet içindeki sıra; aynı milisaniyede yazılan mesajların düzenini korur.</summary>
    public required int Sequence { get; set; }

    public required AssistantMessageRole Role { get; set; }

    public required string Content { get; set; }

    /// <summary>Araç çağrısı ya da sonucu ise aracın adı (ör. "search_trips").</summary>
    public string? ToolName { get; set; }

    public string? ToolCallId { get; set; }

    /// <summary>Araç argümanları ya da sonucu (JSON).</summary>
    public string? ToolPayload { get; set; }

    /// <summary>Arayüzün kullandığı ek veri: kaynaklar, onay kartı vb. (JSON).</summary>
    public string? Metadata { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
