using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace TripWise.Application.Features.Trips;

/// <summary>
/// API'nin kabul ettiği tek tarih biçimi: <c>yyyy-MM-dd</c> (ISO 8601 takvim tarihi, ör. <c>2027-01-02</c>).
/// Metinden <see cref="DateOnly"/>'ye çeviri yalnızca burada yapılır; HTTP katmanı da asistan aracı da bunu kullanır.
/// </summary>
/// <remarks>
/// Neden bu kadar katı? <c>02.01.2027</c> Türkiye'de 2 Ocak, ABD biçiminde 1 Şubat'tır. Esnek ayrıştırma
/// (DateOnly.Parse) sunucunun kültür ayarına göre birini seçer ve yanlış günün seferlerini sessizce döndürür.
/// Belirsiz girdi hata olmalıdır.
/// </remarks>
public static class IsoDate
{
    public const string Format = "yyyy-MM-dd";

    public const string ErrorMessage = "Tarih yyyy-AA-gg biçiminde olmalıdır (ör. 2027-01-02).";

    /// <summary>
    /// ParseExact: yalnızca verilen biçim kabul edilir. InvariantCulture: sonuç sunucunun diline bağlı değildir.
    /// DateTimeStyles.None: baştaki/sondaki boşluk da kabul edilmez. Takvimde olmayan gün (30 Şubat) reddedilir.
    /// </summary>
    public static bool TryParse([NotNullWhen(true)] string? text, out DateOnly date) =>
        DateOnly.TryParseExact(text, Format, CultureInfo.InvariantCulture, DateTimeStyles.None, out date);

    public static string ToText(DateOnly date) => date.ToString(Format, CultureInfo.InvariantCulture);
}
