using TripWise.Domain.Common;

namespace TripWise.Domain.Messaging;

/// <summary>
/// Outbox kaydı: iş verisiyle aynı transaction içinde yazılır, arka plan işi sonradan gönderir.
/// Böylece "rezervasyon onaylandı ama e-posta kuyruğa girmedi" durumu oluşmaz.
/// </summary>
public sealed class OutboxMessage : Entity
{
    /// <summary>Mesaj türü (ör. "ticket.issued"); işleyici bununla seçilir.</summary>
    public required string Type { get; set; }

    /// <summary>JSON gövde.</summary>
    public required string Payload { get; set; }

    public DateTime OccurredAt { get; set; } = DateTime.UtcNow;

    public DateTime? ProcessedAt { get; set; }

    public int Attempts { get; set; }

    public DateTime? NextAttemptAt { get; set; }

    public string? LastError { get; set; }
}
