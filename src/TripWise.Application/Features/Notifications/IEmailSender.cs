namespace TripWise.Application.Features.Notifications;

/// <param name="MessageId">
/// The e-mail's <c>Message-ID</c> header. Derived from the outbox row; if the same row is sent twice, both e-mails
/// carry the same id and the receiving side (or the support team) can recognize the duplicate.
/// </param>
public sealed record EmailMessage(string MessageId, string To, string Subject, string TextBody, string HtmlBody);

/// <summary>Sends e-mail. Its implementation is in Infrastructure (SMTP); Application knows only this interface.</summary>
public interface IEmailSender
{
    /// <exception cref="EmailDeliveryException">Could not be sent; <see cref="EmailDeliveryException.IsTransient"/> tells whether it is worth retrying.</exception>
    Task SendAsync(EmailMessage message, CancellationToken cancellationToken);
}

/// <summary>
/// The e-mail could not be sent. SMTP error codes fall into two classes: 4xx transient (server busy, mailbox full; retry
/// later), 5xx permanent (no such address, message rejected; retrying does not change the outcome). Connection errors
/// and timeouts count as transient.
/// </summary>
public sealed class EmailDeliveryException : Exception
{
    public EmailDeliveryException()
    {
    }

    public EmailDeliveryException(string message)
        : base(message)
    {
    }

    public EmailDeliveryException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public EmailDeliveryException(string message, bool isTransient, Exception? innerException = null)
        : base(message, innerException)
    {
        IsTransient = isTransient;
    }

    public bool IsTransient { get; } = true;
}
