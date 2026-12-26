using TripWise.Application.Common.Messaging;
using TripWise.Application.Features.Payments;
using TripWise.Application.Features.Reservations;

namespace TripWise.Application.Features.Notifications;

/// <summary>
/// Common base of the outbox handlers that send reservation e-mails: reads the reservation, determines the recipient, sends
/// the e-mail and translates a permanent SMTP error into the error the outbox understands.
/// </summary>
internal abstract class ReservationEmailHandler<TPayload>(ReservationReader reader, IEmailSender emailSender) : IOutboxMessageHandler
    where TPayload : class
{
    public abstract string MessageType { get; }

    public async Task HandleAsync(OutboxEnvelope message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);

        var payload = OutboxMessages.ReadPayload<TPayload>(message);

        // The e-mail's content (trip, seat, ticket number) is read from the database at send time; the payload carries only
        // "which reservation" and the values that had to be fixed at that moment (e.g. the refund amount).
        var reservation = await reader.FindAsync(ReservationIdOf(payload), cancellationToken)
            ?? throw new OutboxPermanentException($"Rezervasyon bulunamadı: {ReservationIdOf(payload)}");

        var recipient = reservation.ContactEmail ?? ContactEmailOf(payload);

        if (string.IsNullOrWhiteSpace(recipient))
        {
            throw new OutboxPermanentException($"Rezervasyonun iletişim e-postası yok: {reservation.Id}");
        }

        try
        {
            await emailSender.SendAsync(Compose(message.Id, recipient, reservation, payload), cancellationToken);
        }
        catch (EmailDeliveryException exception) when (!exception.IsTransient)
        {
            throw new OutboxPermanentException(exception.Message, exception);
        }
    }

    protected abstract Guid ReservationIdOf(TPayload payload);

    protected abstract string? ContactEmailOf(TPayload payload);

    protected abstract EmailMessage Compose(Guid outboxMessageId, string recipient, ReservationDto reservation, TPayload payload);
}

/// <summary><c>ticket.issued</c>: the payment succeeded, the ticket e-mail goes out.</summary>
internal sealed class TicketIssuedEmailHandler(ReservationReader reader, IEmailSender emailSender)
    : ReservationEmailHandler<TicketIssuedMessage>(reader, emailSender)
{
    public override string MessageType => TicketIssuedMessage.MessageType;

    protected override Guid ReservationIdOf(TicketIssuedMessage payload) => payload.ReservationId;

    protected override string? ContactEmailOf(TicketIssuedMessage payload) => payload.ContactEmail;

    protected override EmailMessage Compose(Guid outboxMessageId, string recipient, ReservationDto reservation, TicketIssuedMessage payload) =>
        ReservationEmailComposer.TicketIssued(outboxMessageId, recipient, reservation);
}

/// <summary><c>reservation.cancelled</c>: a confirmed reservation was cancelled, the cancellation and refund e-mail goes out.</summary>
internal sealed class ReservationCancelledEmailHandler(ReservationReader reader, IEmailSender emailSender)
    : ReservationEmailHandler<ReservationCancelledMessage>(reader, emailSender)
{
    public override string MessageType => ReservationCancelledMessage.MessageType;

    protected override Guid ReservationIdOf(ReservationCancelledMessage payload) => payload.ReservationId;

    protected override string? ContactEmailOf(ReservationCancelledMessage payload) => payload.ContactEmail;

    protected override EmailMessage Compose(Guid outboxMessageId, string recipient, ReservationDto reservation, ReservationCancelledMessage payload) =>
        ReservationEmailComposer.ReservationCancelled(outboxMessageId, recipient, reservation, payload);
}
