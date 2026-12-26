namespace TripWise.Application.Common.Messaging;

/// <summary>A message taken from the outbox, waiting to be processed.</summary>
/// <param name="Attempt">The attempt number (the first attempt is 1).</param>
public sealed record OutboxEnvelope(Guid Id, string Type, string Payload, DateTime OccurredAt, int Attempt);

/// <summary>
/// Handles one outbox message type. The outbox job matches the message by <see cref="MessageType"/> and calls it.
/// </summary>
/// <remarks>
/// Delivery is <b>at least once</b>: the same message may arrive more than once (if the process crashes after the
/// handler has sent it but before the row is marked). The handler must account for this. Success: the method returns
/// normally. Transient failure: any exception (retried). Permanent failure: <see cref="OutboxPermanentException"/> (never retried).
/// </remarks>
public interface IOutboxMessageHandler
{
    /// <summary>The <c>OutboxMessage.Type</c> value (e.g. "ticket.issued").</summary>
    string MessageType { get; }

    Task HandleAsync(OutboxEnvelope message, CancellationToken cancellationToken);
}
