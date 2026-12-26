namespace TripWise.Application.Common.Security;

/// <summary>
/// JWT settings (the "Jwt" section). The Api layer validates tokens with them; the auth feature issues tokens with the same settings.
/// <see cref="SigningKey"/> is secret: it comes only from the environment variable (Jwt__SigningKey).
/// </summary>
public sealed class JwtOptions
{
    public const string SectionName = "Jwt";
    public const int MinSigningKeyLength = 32;

    public string Issuer { get; set; } = "tripwise-api";

    public string Audience { get; set; } = "tripwise-clients";

    public string SigningKey { get; set; } = string.Empty;

    public int AccessTokenMinutes { get; set; } = 15;

    public int RefreshTokenDays { get; set; } = 14;
}
