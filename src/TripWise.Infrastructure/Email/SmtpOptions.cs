namespace TripWise.Infrastructure.Email;

public sealed class SmtpOptions
{
    public const string SectionName = "Smtp";

    public string Host { get; init; } = "localhost";

    /// <summary>Yerelde Mailpit: compose içinden 1025, host'tan 1026.</summary>
    public int Port { get; init; } = 1025;

    /// <summary><c>None</c> (yerel Mailpit), <c>StartTls</c> ya da <c>SslOnConnect</c>.</summary>
    public SmtpSecurity Security { get; init; } = SmtpSecurity.None;

    /// <summary>Boşsa kimlik doğrulama yapılmaz. Parola yalnızca ortam değişkeninden gelir (<c>Smtp__Password</c>).</summary>
    public string? Username { get; init; }

    public string? Password { get; init; }

    public string FromAddress { get; init; } = "bilet@tripwise.local";

    public string FromName { get; init; } = "TripWise";

    /// <summary>
    /// Bağlantı ve her SMTP komutu için zaman aşımı. Outbox kirasından (<c>Jobs:Outbox:Lease</c>) belirgin biçimde
    /// kısa olmalıdır; yoksa yavaş bir sunucu yüzünden kira dolar ve aynı mesajı ikinci bir işleyici de alır.
    /// </summary>
    public int TimeoutMilliseconds { get; init; } = 10_000;
}

public enum SmtpSecurity
{
    None,
    StartTls,
    SslOnConnect,
}
