namespace TripWise.Application.Common.Messaging;

/// <summary>Outbox'tan alınmış, işlenmeyi bekleyen mesaj.</summary>
/// <param name="Attempt">Kaçıncı deneme olduğu (ilk deneme 1).</param>
public sealed record OutboxEnvelope(Guid Id, string Type, string Payload, DateTime OccurredAt, int Attempt);

/// <summary>
/// Bir outbox mesaj türünü işler. Outbox işi mesajı <see cref="MessageType"/> ile eşleştirip çağırır.
/// </summary>
/// <remarks>
/// Teslim <b>en az bir kez</b>dir: aynı mesaj birden çok kez gelebilir (işleyici gönderdikten sonra, satır
/// işaretlenmeden süreç çökerse). İşleyici bunu göz önünde tutmalıdır. Başarı: metot normal döner. Geçici hata:
/// herhangi bir exception (yeniden denenir). Kalıcı hata: <see cref="OutboxPermanentException"/> (bir daha denenmez).
/// </remarks>
public interface IOutboxMessageHandler
{
    /// <summary><c>OutboxMessage.Type</c> değeri (ör. "ticket.issued").</summary>
    string MessageType { get; }

    Task HandleAsync(OutboxEnvelope message, CancellationToken cancellationToken);
}
