using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using MimeKit;

namespace TripWise.IntegrationTests.BackgroundJobs;

/// <summary>
/// An in-test server that speaks just enough SMTP (EHLO, MAIL FROM, RCPT TO, DATA, QUIT). The real
/// sender code (MailKit) connects to it unchanged; so the tests exercise not a fake <c>IEmailSender</c> but the real
/// SMTP conversation and real error codes. The server's reply to DATA is set from the test (250 accepted,
/// 451 transient error, 554 permanent rejection).
/// </summary>
internal sealed class FakeSmtpServer : IAsyncDisposable
{
    public static readonly SmtpReply Accepted = new(250, "2.0.0 OK");

    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _stopping = new();
    private readonly ConcurrentQueue<string> _accepted = new();
    private readonly Task _acceptLoop;
    private int _dataAttempts;

    public FakeSmtpServer()
    {
        _listener.Start();
        _acceptLoop = Task.Run(AcceptLoopAsync);
    }

    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    /// <summary>The reply to give once the whole message has arrived; the parameter is the ordinal of the DATA attempt so far (starts at 1).</summary>
    public Func<int, SmtpReply> OnData { get; set; } = _ => Accepted;

    /// <summary>Delay before replying; makes concurrent processors overlap.</summary>
    public TimeSpan Delay { get; set; } = TimeSpan.Zero;

    /// <summary>DATA attempts that reached the server (accepted and rejected).</summary>
    public int DataAttempts => Volatile.Read(ref _dataAttempts);

    /// <summary>Accepted e-mails (answered with 250), parsed.</summary>
    public IReadOnlyList<ReceivedEmail> Emails => [.. _accepted.Select(ReceivedEmail.Parse)];

    public async ValueTask DisposeAsync()
    {
        await _stopping.CancelAsync();
        _listener.Stop();

        try
        {
            await _acceptLoop;
        }
        catch (Exception exception) when (exception is OperationCanceledException or SocketException or ObjectDisposedException)
        {
            // Errors expected during shutdown.
        }

        _stopping.Dispose();
    }

    private async Task AcceptLoopAsync()
    {
        while (!_stopping.IsCancellationRequested)
        {
            var client = await _listener.AcceptTcpClientAsync(_stopping.Token);
            _ = Task.Run(() => ServeAsync(client));
        }
    }

    private async Task ServeAsync(TcpClient client)
    {
        try
        {
            using (client)
            {
                await using var stream = client.GetStream();

                // Latin1: each byte maps to a single character; the message body is read intact and parsed afterwards.
                using var reader = new StreamReader(stream, Encoding.Latin1);
                await using var writer = new StreamWriter(stream, Encoding.Latin1) { NewLine = "\r\n", AutoFlush = true };

                await writer.WriteLineAsync("220 fake.smtp.test ESMTP");

                while (await reader.ReadLineAsync(_stopping.Token) is { } line)
                {
                    var command = line.Length >= 4 ? line[..4].ToUpperInvariant() : line.ToUpperInvariant();

                    switch (command)
                    {
                        case "EHLO":
                            await writer.WriteLineAsync("250-fake.smtp.test");
                            await writer.WriteLineAsync("250 SIZE 10485760");
                            break;
                        case "DATA":
                            await writer.WriteLineAsync("354 End data with <CR><LF>.<CR><LF>");
                            var message = await ReadDataAsync(reader);
                            var attempt = Interlocked.Increment(ref _dataAttempts);

                            if (Delay > TimeSpan.Zero)
                            {
                                await Task.Delay(Delay, _stopping.Token);
                            }

                            var reply = OnData(attempt);

                            if (reply.Code == Accepted.Code)
                            {
                                _accepted.Enqueue(message);
                            }

                            await writer.WriteLineAsync($"{reply.Code} {reply.Text}");
                            break;
                        case "QUIT":
                            await writer.WriteLineAsync("221 2.0.0 Bye");
                            return;
                        default:
                            // HELO, MAIL FROM, RCPT TO, RSET, NOOP.
                            await writer.WriteLineAsync("250 2.0.0 OK");
                            break;
                    }
                }
            }
        }
        catch (Exception exception) when (exception is IOException or SocketException or OperationCanceledException or ObjectDisposedException)
        {
            // The client dropped the connection or the server is shutting down.
        }
    }

    private async Task<string> ReadDataAsync(StreamReader reader)
    {
        var builder = new StringBuilder();

        while (await reader.ReadLineAsync(_stopping.Token) is { } line && line != ".")
        {
            // SMTP "dot stuffing": lines starting with a dot are sent with two dots.
            builder.Append(line.StartsWith("..", StringComparison.Ordinal) ? line[1..] : line).Append("\r\n");
        }

        return builder.ToString();
    }
}

internal sealed record SmtpReply(int Code, string Text);

internal sealed record ReceivedEmail(string MessageId, string To, string From, string Subject, string TextBody, string HtmlBody)
{
    public static ReceivedEmail Parse(string raw)
    {
        using var stream = new MemoryStream(Encoding.Latin1.GetBytes(raw));
        using var mime = MimeMessage.Load(stream);

        return new ReceivedEmail(
            mime.MessageId ?? string.Empty,
            mime.To.Mailboxes.Single().Address,
            mime.From.Mailboxes.Single().Address,
            mime.Subject ?? string.Empty,
            mime.TextBody ?? string.Empty,
            mime.HtmlBody ?? string.Empty);
    }
}
