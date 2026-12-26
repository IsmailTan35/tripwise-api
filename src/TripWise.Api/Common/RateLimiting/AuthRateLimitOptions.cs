namespace TripWise.Api.Common.RateLimiting;

/// <summary>
/// Kimlik uç noktalarının (giriş, kayıt, yenileme) hız sınırı; "RateLimiting:Auth" bölümü. Ortam değişkeni
/// karşılığı: <c>RateLimiting__Auth__PermitLimit</c>. Entegrasyon testleri <c>Enabled=false</c> ile kapatır.
/// </summary>
public sealed class AuthRateLimitOptions
{
    public const string SectionName = "RateLimiting:Auth";

    public bool Enabled { get; set; } = true;

    /// <summary>Bir pencerede, IP ve uç nokta başına izin verilen istek sayısı.</summary>
    public int PermitLimit { get; set; } = 10;

    /// <summary>Pencere uzunluğu (saniye).</summary>
    public int WindowSeconds { get; set; } = 60;
}
