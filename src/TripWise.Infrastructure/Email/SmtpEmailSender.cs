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
/// Sends e-mail over SMTP (MailKit). A new connection is opened per send: sending is infrequent and in the background,
/// so a connection pool is not worth the complexity. SMTP-specific errors are translated to
/// <see cref="EmailDeliveryException"/>; the upper layer answers "is it worth retrying" without knowing protocol details.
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

            // "using": the connection is closed when the block ends (the equivalent of try/finally + close in TypeScript).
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

        // multipart/alternative: plain-text and HTML forms of the same content; the client picks the one it can display.
        mime.Body = new BodyBuilder { TextBody = message.TextBody, HtmlBody = message.HtmlBody }.ToMessageBody();
        return mime;
    }

    /// <summary>
    /// Error classification. Permanent: a 5xx reply from the server (no such address, message rejected). Transient: a 4xx
    /// reply, connection failure, timeout, protocol error, authentication error (goes away once the configuration is
    /// fixed; the attempt limit prevents an infinite loop). The caller's cancellation (application shutting down) is not translated.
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
