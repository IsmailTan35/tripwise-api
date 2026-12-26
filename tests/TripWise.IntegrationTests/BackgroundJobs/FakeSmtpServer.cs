using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using MimeKit;

namespace TripWise.IntegrationTests.BackgroundJobs;

/// <summary>
/// Test içinde çalışan, SMTP'nin yeterli kadarını konuşan sunucu (EHLO, MAIL FROM, RCPT TO, DATA, QUIT). Gerçek
/// gönderici kod (MailKit) hiç değişmeden buna bağlanır; böylece testler sahte bir <c>IEmailSender</c> değil, gerçek
/// SMTP konuşmasını ve gerçek hata kodlarını sınar. Sunucunun DATA'ya vereceği yanıt testten ayarlanır (250 kabul,
/// 451 geçici hata, 554 kalıcı ret).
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

    /// <summary>İletinin tamamı geldikten sonra verilecek yanıt; parametre, o ana kadarki DATA denemelerinin sırasıdır (1'den başlar).</summary>
    public Func<int, SmtpReply> OnData { get; set; } = _ => Accepted;

    /// <summary>Yanıttan önce beklenen süre; eşzamanlı işleyicilerin üst üste binmesini sağlar.</summary>
    public TimeSpan Delay { get; set; } = TimeSpan.Zero;

    /// <summary>Sunucuya ulaşan DATA denemeleri (kabul edilen ve reddedilenler).</summary>
    public int DataAttempts => Volatile.Read(ref _dataAttempts);

    /// <summary>Kabul edilen (250 ile yanıtlanan) e-postalar, ayrıştırılmış olarak.</summary>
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
            // Kapanış sırasında beklenen hatalar.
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

                // Latin1: her bayt tek karaktere karşılık gelir; ileti gövdesi bozulmadan okunup sonra ayrıştırılır.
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
            // İstemci bağlantıyı kesti ya da sunucu kapanıyor.
        }
    }

    private async Task<string> ReadDataAsync(StreamReader reader)
    {
        var builder = new StringBuilder();

        while (await reader.ReadLineAsync(_stopping.Token) is { } line && line != ".")
        {
            // SMTP "nokta doldurma": nokta ile başlayan satırlar iki noktayla gönderilir.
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
