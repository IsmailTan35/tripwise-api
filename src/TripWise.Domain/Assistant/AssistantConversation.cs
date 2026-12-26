using TripWise.Domain.Common;

namespace TripWise.Domain.Assistant;

/// <summary>A conversation between the user and the assistant.</summary>
public sealed class AssistantConversation : Entity
{
    private readonly List<AssistantMessage> _messages = [];

    public required Guid UserId { get; set; }

    public string? Title { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public DateTime LastMessageAt { get; set; } = DateTime.UtcNow;

    public IReadOnlyCollection<AssistantMessage> Messages => _messages;

    public void AddMessage(AssistantMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        _messages.Add(message);
        LastMessageAt = message.CreatedAt;
    }
}
