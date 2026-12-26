using System.Diagnostics;
using System.Net.Sockets;
using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Options;
using MimeKit;
using TripWise.Application.Common.Telemetry;
using TripWise.Application.Features.Notifications;

namespace TripWise.Infrastructure.Email;

/// <summary>
/// SMTP ile e-posta gönderir (MailKit). Her gönderimde yeni bağlantı açılır: gönderim seyrek ve arka plandadır,
/// bağlantı havuzunun karmaşıklığına değmez. SMTP'ye özgü hatalar <see cref="EmailDeliveryException"/> tipine
/// çevrilir; üst katman "yeniden denemeye değer mi" sorusunu protokol ayrıntısı bilmeden yanıtlar.
/// </summary>
internal sealed class SmtpEmailSender(IOptions<SmtpOptions> options) : IEmailSender
{
    public async Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);

        var smtp = options.Value;

        using var activity = TripWiseTelemetry.ActivitySource.StartActivity("smtp.send", ActivityKind.Client);
        activity?.SetTag("server.address", smtp.Host);
        activity?.SetTag("server.port", smtp.Port);
        activity?.SetTag("email.message_id", message.MessageId);

        try
        {
            using var mime = BuildMime(message, smtp);

            // "using": blok bitince bağlantı kapatılır (TypeScript'teki try/finally + close karşılığı).
            using var client = new SmtpClient { Timeout = smtp.TimeoutMilliseconds };

            await client.ConnectAsync(smtp.Host, smtp.Port, ToSocketOptions(smtp.Security), cancellationToken);

            if (!string.IsNullOrEmpty(smtp.Username))
            {
                await client.AuthenticateAsync(smtp.Username, smtp.Password ?? string.Empty, cancellationToken);
            }

            await client.SendAsync(mime, cancellationToken);
            await client.DisconnectAsync(quit: true, cancellationToken);
        }
        catch (Exception exception) when (Translate(exception, cancellationToken) is { } translated)
        {
            activity?.SetStatus(ActivityStatusCode.Error, translated.Message);
            throw translated;
        }
    }

    private static MimeMessage BuildMime(EmailMessage message, SmtpOptions smtp)
    {
        var mime = new MimeMessage { Subject = message.Subject, MessageId = message.MessageId };

        try
        {
            mime.From.Add(new MailboxAddress(smtp.FromName, smtp.FromAddress));
            mime.To.Add(MailboxAddress.Parse(message.To));
        }
        catch (ParseException exception)
        {
            mime.Dispose();
            throw new EmailDeliveryException($"Geçersiz e-posta adresi: {exception.Message}", isTransient: false, exception);
        }

        // multipart/alternative: aynı içeriğin düz metin ve HTML biçimi; istemci gösterebildiğini seçer.
        mime.Body = new BodyBuilder { TextBody = message.TextBody, HtmlBody = message.HtmlBody }.ToMessageBody();
        return mime;
    }

    /// <summary>
    /// Hata sınıflandırması. Kalıcı: sunucunun 5xx yanıtı (adres yok, ileti reddedildi). Geçici: 4xx yanıtı, bağlantı
    /// kurulamaması, zaman aşımı, protokol hatası, kimlik doğrulama hatası (yapılandırma düzelince geçer; deneme
    /// sayısı sınırı sonsuz döngüyü engeller). Çağıranın iptali (uygulama kapanıyor) çevrilmez.
    /// </summary>
    private static EmailDeliveryException? Translate(Exception exception, CancellationToken cancellationToken) => exception switch
    {
        EmailDeliveryException => null,
        OperationCanceledException when cancellationToken.IsCancellationRequested => null,
        SmtpCommandException command => new EmailDeliveryException(
            $"SMTP {(int)command.StatusCode}: {command.Message}",
            isTransient: (int)command.StatusCode < 500,
            command),
        SmtpProtocolException or AuthenticationException or SslHandshakeException or ServiceNotConnectedException
            or IOException or SocketException or TimeoutException or OperationCanceledException =>
            new EmailDeliveryException($"SMTP sunucusuna ulaşılamadı: {exception.Message}", isTransient: true, exception),
        _ => null,
    };

    private static SecureSocketOptions ToSocketOptions(SmtpSecurity security) => security switch
    {
        SmtpSecurity.StartTls => SecureSocketOptions.StartTls,
        SmtpSecurity.SslOnConnect => SecureSocketOptions.SslOnConnect,
        _ => SecureSocketOptions.None,
    };
}
