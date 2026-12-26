using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;

namespace TripWise.Application.Features.Auth;

/// <summary>
/// Yenileme belirtecinin üretimi ve özetlenmesi. Belirteç JWT değildir; anlam taşımayan rastgele bir dizgedir
/// (opaque token). Geçerli olup olmadığına her seferinde veritabanına bakılarak karar verilir; bu yüzden
/// istenildiği an iptal edilebilir.
/// </summary>
public static class RefreshTokenValue
{
    /// <summary>256 bit rastgelelik: tahmin etmek ya da özetinden geri bulmak pratikte olanaksızdır.</summary>
    public const int ByteLength = 32;

    /// <summary>İstemciden gelen değerin kabul edilen en büyük uzunluğu (gereksiz büyük girdiyi özetlememek için).</summary>
    public const int MaxLength = 200;

    /// <summary>Veritabanındaki <c>TokenHash</c> sütununun uzunluğu: SHA-256 → 32 bayt → 64 hex karakter.</summary>
    public const int HashLength = 64;

    /// <summary>İstemciye verilecek yeni belirteç (URL'de güvenli Base64, 43 karakter).</summary>
    public static string Generate() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(ByteLength));

    /// <summary>
    /// Veritabanında saklanan değer. Parolalardaki gibi yavaş ve tuzlu bir özet (PBKDF2, bcrypt) gerekmez:
    /// o yöntemler <i>tahmin edilebilir</i> girdileri korur, buradaki girdi zaten 256 bit rastgeledir. Düz SHA-256
    /// ayrıca belirteci tek sorguda (benzersiz indeksle) bulmayı sağlar.
    /// </summary>
    public static string Hash(string token)
    {
        ArgumentNullException.ThrowIfNull(token);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
    }
}
