using TripWise.Domain.Common;

namespace TripWise.Domain.Assistant;

/// <summary>Record of a single call to the model: for measuring cost, latency and the routing decision.</summary>
public sealed class AiCallLog : Entity
{
    public Guid? ConversationId { get; set; }

    public Guid? UserId { get; set; }

    /// <summary>Call kind (e.g. "chat", "embedding").</summary>
    public required string Operation { get; set; }

    public required string Model { get; set; }

    /// <summary>Model tier (e.g. "fast", "strong").</summary>
    public required string Tier { get; set; }

    public int PromptTokens { get; set; }

    public int CompletionTokens { get; set; }

    public int LatencyMs { get; set; }

    /// <summary>Estimated cost computed with the configured virtual unit price.</summary>
    public decimal EstimatedCost { get; set; }

    /// <summary>Why this tier was chosen.</summary>
    public string? RoutingReason { get; set; }

    public bool Succeeded { get; set; } = true;

    public string? Error { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
