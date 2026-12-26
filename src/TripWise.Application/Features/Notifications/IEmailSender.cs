namespace TripWise.Application.Features.Notifications;

/// <param name="MessageId">
/// E-postanın <c>Message-ID</c> başlığı. Outbox satırından türetilir; aynı satır iki kez gönderilirse iki e-posta
/// aynı kimliği taşır ve alıcı taraf (ya da destek ekibi) yinelenmeyi tanıyabilir.
/// </param>
public sealed record EmailMessage(string MessageId, string To, string Subject, string TextBody, string HtmlBody);

/// <summary>E-posta gönderir. Uygulaması Infrastructure'dadır (SMTP); Application yalnızca bu arayüzü bilir.</summary>
public interface IEmailSender
{
    /// <exception cref="EmailDeliveryException">Gönderilemedi; <see cref="EmailDeliveryException.IsTransient"/> yeniden denemeye değip değmeyeceğini söyler.</exception>
    Task SendAsync(EmailMessage message, CancellationToken cancellationToken);
}

/// <summary>
/// E-posta gönderilemedi. SMTP'de hata kodları iki sınıftır: 4xx geçici (sunucu meşgul, posta kutusu dolu; sonra
/// yeniden dene), 5xx kalıcı (adres yok, ileti reddedildi; yeniden denemek sonucu değiştirmez). Bağlantı hataları
/// ve zaman aşımları geçici sayılır.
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
