using TripWise.Domain.Common;

namespace TripWise.Domain.Messaging;

/// <summary>
/// Outbox record: written in the same transaction as the business data and sent later by a background job.
/// This way the "reservation confirmed but the e-mail was never queued" situation cannot occur.
/// </summary>
/// <remarks>
/// A row is in one of three states: pending (<see cref="ProcessedAt"/> and <see cref="FailedAt"/> empty),
/// sent (<see cref="ProcessedAt"/> set) or permanently failed (<see cref="FailedAt"/> set).
/// </remarks>
public sealed class OutboxMessage : Entity
{
    /// <summary>Message type (e.g. "ticket.issued"); the handler is selected by it.</summary>
    public required string Type { get; set; }

    /// <summary>JSON body.</summary>
    public required string Payload { get; set; }

    public DateTime OccurredAt { get; set; } = DateTime.UtcNow;

    public DateTime? ProcessedAt { get; set; }

    /// <summary>How many times the row has been claimed for processing (claim count).</summary>
    public int Attempts { get; set; }

    /// <summary>
    /// The earliest moment the row can be claimed again. It has two meanings: when a processor claims the row it writes the
    /// "lease" end here (until then no other processor sees the row); on a transient error, the time of the next attempt.
    /// </summary>
    public DateTime? NextAttemptAt { get; set; }

    public string? LastError { get; set; }

    /// <summary>
    /// Permanent error: the row is never retried (dead letter). If set, <see cref="LastError"/> carries the reason; after
    /// manual inspection and a fix, the row can be re-queued by clearing this field.
    /// </summary>
    public DateTime? FailedAt { get; set; }

    /// <summary>
    /// W3C trace context (<c>traceparent</c>) of the request that wrote the message. The processor links its own span to
    /// it; this way the payment request and the e-mail sent seconds later appear in the same trace.
    /// </summary>
    public string? TraceParent { get; set; }
}
