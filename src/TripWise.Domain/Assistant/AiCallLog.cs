using TripWise.Domain.Common;

namespace TripWise.Domain.Assistant;

/// <summary>Modele yapılan tek çağrının kaydı: maliyet, gecikme ve yönlendirme kararını ölçmek için.</summary>
public sealed class AiCallLog : Entity
{
    public Guid? ConversationId { get; set; }

    public Guid? UserId { get; set; }

    /// <summary>Çağrı türü (ör. "chat", "embedding").</summary>
    public required string Operation { get; set; }

    public required string Model { get; set; }

    /// <summary>Model katmanı (ör. "fast", "strong").</summary>
    public required string Tier { get; set; }

    public int PromptTokens { get; set; }

    public int CompletionTokens { get; set; }

    public int LatencyMs { get; set; }

    /// <summary>Yapılandırılmış sanal birim fiyatla hesaplanan tahmini maliyet.</summary>
    public decimal EstimatedCost { get; set; }

    /// <summary>Bu katmanın neden seçildiği.</summary>
    public string? RoutingReason { get; set; }

    public bool Succeeded { get; set; } = true;

    public string? Error { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
