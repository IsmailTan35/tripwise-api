namespace TripWise.Application.Common.Messaging;

/// <summary>
/// Mesaj yeniden denense de işlenemez: gövde bozuk, alıcı adresi yok ya da sunucu adresi kalıcı olarak reddetti.
/// Outbox işi bu hatada beklemeden satırı "kalıcı olarak başarısız" işaretler.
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
