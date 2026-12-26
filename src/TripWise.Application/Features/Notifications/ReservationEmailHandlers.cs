using TripWise.Application.Common.Messaging;
using TripWise.Application.Features.Payments;
using TripWise.Application.Features.Reservations;

namespace TripWise.Application.Features.Notifications;

/// <summary>
/// Rezervasyon e-postası gönderen outbox işleyicilerinin ortak tabanı: rezervasyonu okur, alıcıyı belirler, e-postayı
/// gönderir ve kalıcı SMTP hatasını outbox'ın anladığı hataya çevirir.
/// </summary>
internal abstract class ReservationEmailHandler<TPayload>(ReservationReader reader, IEmailSender emailSender) : IOutboxMessageHandler
    where TPayload : class
{
    public abstract string MessageType { get; }

    public async Task HandleAsync(OutboxEnvelope message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);

        var payload = OutboxMessages.ReadPayload<TPayload>(message);

        // E-postanın içeriği (sefer, koltuk, bilet numarası) gönderim anında veritabanından okunur; gövde yalnızca
        // "hangi rezervasyon" bilgisini ve o anda sabitlenmesi gereken değerleri (ör. iade tutarı) taşır.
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

/// <summary><c>ticket.issued</c>: ödeme başarılı oldu, bilet e-postası gider.</summary>
internal sealed class TicketIssuedEmailHandler(ReservationReader reader, IEmailSender emailSender)
    : ReservationEmailHandler<TicketIssuedMessage>(reader, emailSender)
{
    public override string MessageType => TicketIssuedMessage.MessageType;

    protected override Guid ReservationIdOf(TicketIssuedMessage payload) => payload.ReservationId;

    protected override string? ContactEmailOf(TicketIssuedMessage payload) => payload.ContactEmail;

    protected override EmailMessage Compose(Guid outboxMessageId, string recipient, ReservationDto reservation, TicketIssuedMessage payload) =>
        ReservationEmailComposer.TicketIssued(outboxMessageId, recipient, reservation);
}

/// <summary><c>reservation.cancelled</c>: kesinleşmiş rezervasyon iptal edildi, iptal ve iade e-postası gider.</summary>
internal sealed class ReservationCancelledEmailHandler(ReservationReader reader, IEmailSender emailSender)
    : ReservationEmailHandler<ReservationCancelledMessage>(reader, emailSender)
{
    public override string MessageType => ReservationCancelledMessage.MessageType;

    protected override Guid ReservationIdOf(ReservationCancelledMessage payload) => payload.ReservationId;

    protected override string? ContactEmailOf(ReservationCancelledMessage payload) => payload.ContactEmail;

    protected override EmailMessage Compose(Guid outboxMessageId, string recipient, ReservationDto reservation, ReservationCancelledMessage payload) =>
        ReservationEmailComposer.ReservationCancelled(outboxMessageId, recipient, reservation, payload);
}
