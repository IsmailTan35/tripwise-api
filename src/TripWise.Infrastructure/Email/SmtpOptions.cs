namespace TripWise.Infrastructure.Email;

public sealed class SmtpOptions
{
    public const string SectionName = "Smtp";

    public string Host { get; init; } = "localhost";

    /// <summary>Mailpit locally: 1025 from inside compose, 1026 from the host.</summary>
    public int Port { get; init; } = 1025;

    /// <summary><c>None</c> (local Mailpit), <c>StartTls</c> or <c>SslOnConnect</c>.</summary>
    public SmtpSecurity Security { get; init; } = SmtpSecurity.None;

    /// <summary>If empty, no authentication is performed. The password comes only from an environment variable (<c>Smtp__Password</c>).</summary>
    public string? Username { get; init; }

    public string? Password { get; init; }

    public string FromAddress { get; init; } = "bilet@tripwise.local";

    public string FromName { get; init; } = "TripWise";

    /// <summary>
    /// Timeout for the connection and for each SMTP command. Must be clearly shorter than the outbox lease
    /// (<c>Jobs:Outbox:Lease</c>); otherwise a slow server lets the lease expire and a second processor picks up the same message.
    /// </summary>
    public int TimeoutMilliseconds { get; init; } = 10_000;
}

public enum SmtpSecurity
{
    None,
    StartTls,
    SslOnConnect,
}
