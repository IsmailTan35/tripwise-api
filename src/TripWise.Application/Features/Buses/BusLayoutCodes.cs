using TripWise.Domain.Companies;

namespace TripWise.Application.Features.Buses;

/// <summary>
/// Koltuk düzeninin API'deki yazımı: "2+1" ve "2+2". Enum adı (<c>TwoPlusOne</c>) yerine yolcunun ve arayüzün
/// kullandığı gösterim döner; arayüzün <c>BusLayout</c> tipi de bu iki değerdir.
/// </summary>
public static class BusLayoutCodes
{
    public const string TwoPlusOne = "2+1";
    public const string TwoPlusTwo = "2+2";

    public static string ToCode(BusLayout layout) => layout == BusLayout.TwoPlusOne ? TwoPlusOne : TwoPlusTwo;

    // "out" parametresi: metot hem başarıyı (bool) hem de değeri döner; int.TryParse ile aynı kalıp.
    public static bool TryParse(string? code, out BusLayout layout)
    {
        switch (code?.Trim())
        {
            case TwoPlusOne:
                layout = BusLayout.TwoPlusOne;
                return true;
            case TwoPlusTwo:
                layout = BusLayout.TwoPlusTwo;
                return true;
            default:
                layout = default;
                return false;
        }
    }
}
