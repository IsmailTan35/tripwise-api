namespace TripWise.Application.Common.Security;

/// <summary>
/// JWT ayarları ("Jwt" bölümü). Api katmanı bunlarla belirteci doğrular; kimlik özelliği aynı ayarlarla üretir.
/// <see cref="SigningKey"/> gizlidir: yalnızca ortam değişkeninden (Jwt__SigningKey) gelir.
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
