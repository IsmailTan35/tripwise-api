using TripWise.Domain.Common;

namespace TripWise.Domain.Assistant;

/// <summary>A single message in the conversation: user, assistant or tool result.</summary>
public sealed class AssistantMessage : Entity
{
    public Guid ConversationId { get; set; }

    /// <summary>Position within the conversation; preserves the order of messages written in the same millisecond.</summary>
    public required int Sequence { get; set; }

    public required AssistantMessageRole Role { get; set; }

    public required string Content { get; set; }

    /// <summary>The tool's name if this is a tool call or result (e.g. "search_trips").</summary>
    public string? ToolName { get; set; }

    public string? ToolCallId { get; set; }

    /// <summary>Tool arguments or result (JSON).</summary>
    public string? ToolPayload { get; set; }

    /// <summary>Extra data used by the UI: sources, confirmation card etc. (JSON).</summary>
    public string? Metadata { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
