namespace TripWise.Application.Common.Messaging;

/// <summary>
/// The message cannot be processed even if retried: malformed payload, no recipient address, or the server permanently
/// rejected the address. On this error the outbox job marks the row "permanently failed" without waiting.
/// </summary>
public sealed class OutboxPermanentException : Exception
{
    public OutboxPermanentException()
    {
    }

    public OutboxPermanentException(string message)
        : base(message)
    {
    }

    public OutboxPermanentException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
