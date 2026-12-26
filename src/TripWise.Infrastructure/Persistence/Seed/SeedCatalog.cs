using TripWise.Domain.Companies;

namespace TripWise.Infrastructure.Persistence.Seed;

/// <summary>
/// Örnek evrenin sabit tanımları: firmalar, duraklar, otobüsler, güzergâhlar ve günlük sefer tarifesi.
/// Politika belgeleri (docs/policies) ve değerlendirme seti (eval) aynı firma ve şehirleri kullanır;
/// buradaki adları değiştirmek onları da etkiler.
/// </summary>
internal static class SeedCatalog
{
    public static readonly (string Code, string Name)[] Amenities =
    [
        ("wifi", "Wi-Fi"),
        ("usb", "USB şarj"),
        ("socket", "Priz"),
        ("screen", "Koltuk ekranı"),
        ("snack", "İkram"),
        ("wide-seat", "Geniş koltuk"),
    ];

    public static readonly CompanySeed[] Companies =
    [
        new("poyraz", "Poyraz Turizm", "destek@poyrazturizm.example", "0850 000 01 01"),
        new("ege-yildizi", "Ege Yıldızı", "destek@egeyildizi.example", "0850 000 02 02"),
        new("bozkir", "Bozkır Ekspres", "destek@bozkirekspres.example", "0850 000 03 03"),
    ];

    /// <summary>Her şehrin ilk durağı ana otogardır; güzergâhlar onu kullanır.</summary>
    public static readonly StationSeed[] Stations =
    [
        new("IST", "İstanbul", "Esenler Otogarı"),
        new("IST2", "İstanbul", "Alibeyköy Cep Otogarı"),
        new("ANK", "Ankara", "AŞTİ"),
        new("IZM", "İzmir", "İzmir Otogarı"),
        new("BRS", "Bursa", "Bursa Terminali"),
        new("ANT", "Antalya", "Antalya Otogarı"),
        new("ESK", "Eskişehir", "Eskişehir Otogarı"),
        new("KON", "Konya", "Konya Otogarı"),
        new("ADA", "Adana", "Adana Merkez Otogarı"),
    ];

    public static readonly BusSeed[] Buses =
    [
        // Poyraz: tamamı 2+1 (36 koltuk), üst segment.
        new("poyraz", "34 PYZ 101", "Mercedes-Benz Travego", BusLayout.TwoPlusOne, 12, ["wifi", "usb", "socket", "screen", "snack", "wide-seat"]),
        new("poyraz", "34 PYZ 102", "Mercedes-Benz Travego", BusLayout.TwoPlusOne, 12, ["wifi", "usb", "socket", "screen", "snack", "wide-seat"]),
        new("poyraz", "34 PYZ 103", "MAN Lion's Coach", BusLayout.TwoPlusOne, 12, ["wifi", "usb", "screen", "snack", "wide-seat"]),
        new("poyraz", "34 PYZ 104", "MAN Lion's Coach", BusLayout.TwoPlusOne, 12, ["wifi", "usb", "screen", "snack", "wide-seat"]),

        // Ege Yıldızı: karışık filo.
        new("ege-yildizi", "35 EGE 201", "Temsa Safir", BusLayout.TwoPlusTwo, 11, ["wifi", "usb", "snack"]),
        new("ege-yildizi", "35 EGE 202", "Neoplan Tourliner", BusLayout.TwoPlusOne, 12, ["wifi", "usb", "socket", "screen", "snack", "wide-seat"]),
        new("ege-yildizi", "35 EGE 203", "Temsa Safir", BusLayout.TwoPlusTwo, 11, ["wifi", "usb", "snack"]),
        new("ege-yildizi", "35 EGE 204", "Temsa Safir", BusLayout.TwoPlusTwo, 11, ["wifi", "usb", "snack"]),

        // Bozkır: tamamı 2+2 (48 koltuk), ekonomik.
        new("bozkir", "42 BZK 301", "Otokar Kent", BusLayout.TwoPlusTwo, 12, ["usb", "snack"]),
        new("bozkir", "42 BZK 302", "Otokar Kent", BusLayout.TwoPlusTwo, 12, ["usb", "snack"]),
        new("bozkir", "42 BZK 303", "Temsa Maraton", BusLayout.TwoPlusTwo, 12, ["wifi", "usb", "snack"]),
        new("bozkir", "42 BZK 304", "Temsa Maraton", BusLayout.TwoPlusTwo, 12, ["wifi", "usb", "snack"]),
    ];

    /// <summary>
    /// Güzergâhlar tek yönlü tanımlanır; ters yön kendiliğinden üretilir (IZM-ANK → ANK-IZM).
    /// Duraklar: (durak kodu, kalkıştan itibaren dakika).
    /// </summary>
    public static readonly RouteSeed[] Routes =
    [
        new("poyraz", 450, [("IST", 0), ("BRS", 150), ("ESK", 270), ("ANK", 420)]),
        new("poyraz", 590, [("IZM", 0), ("ESK", 330), ("ANK", 480)]),
        new("poyraz", 480, [("IST", 0), ("BRS", 150), ("IZM", 420)]),

        new("ege-yildizi", 480, [("IZM", 0), ("BRS", 270), ("IST", 420)]),
        new("ege-yildizi", 460, [("IZM", 0), ("ANT", 420)]),
        new("ege-yildizi", 590, [("IZM", 0), ("ANK", 510)]),

        new("bozkir", 490, [("ANK", 0), ("KON", 180), ("ADA", 480)]),
        new("bozkir", 300, [("KON", 0), ("ANT", 300)]),
        new("bozkir", 590, [("IZM", 0), ("ANK", 540)]),
        new("bozkir", 450, [("ANK", 0), ("IST", 390)]),
    ];

    /// <summary>
    /// Her gün tekrarlanan tarife: (firma, güzergâh kodu, Türkiye saatiyle kalkış, plaka, taban fiyat, tekli koltuk farkı).
    /// İzmir→Ankara hattında her akşam 500 TL altında bir Bozkır seferi vardır (asistanın örnek sorusu için):
    /// taban 420 TL, en yüksek çarpanla bile 500 TL'yi geçmez.
    /// </summary>
    public static readonly ScheduleSeed[] Schedule =
    [
        new("poyraz", "IST-ANK", new TimeOnly(9, 0), "34 PYZ 101", 650, 120),
        new("poyraz", "IST-ANK", new TimeOnly(23, 30), "34 PYZ 102", 700, 120),
        new("poyraz", "ANK-IST", new TimeOnly(10, 0), "34 PYZ 102", 650, 120),
        new("poyraz", "ANK-IST", new TimeOnly(23, 0), "34 PYZ 101", 700, 120),
        new("poyraz", "IZM-ANK", new TimeOnly(20, 0), "34 PYZ 103", 680, 120),
        new("poyraz", "ANK-IZM", new TimeOnly(21, 0), "34 PYZ 104", 680, 120),
        new("poyraz", "IST-IZM", new TimeOnly(8, 30), "34 PYZ 104", 640, 110),
        new("poyraz", "IZM-IST", new TimeOnly(22, 30), "34 PYZ 103", 640, 110),

        new("ege-yildizi", "IZM-IST", new TimeOnly(9, 30), "35 EGE 201", 520, 0),
        new("ege-yildizi", "IZM-IST", new TimeOnly(23, 0), "35 EGE 202", 610, 100),
        new("ege-yildizi", "IST-IZM", new TimeOnly(10, 0), "35 EGE 202", 610, 100),
        new("ege-yildizi", "IST-IZM", new TimeOnly(23, 30), "35 EGE 201", 520, 0),
        new("ege-yildizi", "IZM-ANT", new TimeOnly(8, 0), "35 EGE 203", 470, 0),
        new("ege-yildizi", "ANT-IZM", new TimeOnly(9, 0), "35 EGE 204", 470, 0),
        new("ege-yildizi", "IZM-ANK", new TimeOnly(13, 0), "35 EGE 204", 540, 0),
        new("ege-yildizi", "IZM-ANK", new TimeOnly(22, 0), "35 EGE 203", 520, 0),
        new("ege-yildizi", "ANK-IZM", new TimeOnly(12, 0), "35 EGE 203", 540, 0),
        new("ege-yildizi", "ANK-IZM", new TimeOnly(22, 30), "35 EGE 204", 520, 0),

        new("bozkir", "ANK-ADA", new TimeOnly(8, 0), "42 BZK 301", 430, 0),
        new("bozkir", "ANK-ADA", new TimeOnly(22, 0), "42 BZK 302", 450, 0),
        new("bozkir", "ADA-ANK", new TimeOnly(9, 0), "42 BZK 302", 430, 0),
        new("bozkir", "ADA-ANK", new TimeOnly(21, 30), "42 BZK 301", 450, 0),
        new("bozkir", "KON-ANT", new TimeOnly(7, 30), "42 BZK 303", 320, 0),
        new("bozkir", "ANT-KON", new TimeOnly(15, 0), "42 BZK 303", 320, 0),
        new("bozkir", "IZM-ANK", new TimeOnly(10, 0), "42 BZK 304", 440, 0),
        new("bozkir", "IZM-ANK", new TimeOnly(19, 30), "42 BZK 303", 420, 0),
        new("bozkir", "ANK-IZM", new TimeOnly(9, 30), "42 BZK 301", 440, 0),
        new("bozkir", "ANK-IZM", new TimeOnly(20, 30), "42 BZK 304", 420, 0),
        new("bozkir", "ANK-IST", new TimeOnly(14, 0), "42 BZK 302", 460, 0),
        new("bozkir", "IST-ANK", new TimeOnly(15, 0), "42 BZK 304", 460, 0),
    ];

    /// <summary>Fiyat çarpanının üst sınırı: hafta sonu yoğunluğu (%8) ve günlük oynama (%5).</summary>
    public const decimal MaxPriceMultiplier = 1.08m * 1.05m;
}

internal sealed record CompanySeed(string Slug, string Name, string SupportEmail, string SupportPhone);

internal sealed record StationSeed(string Code, string City, string Name);

internal sealed record BusSeed(string CompanySlug, string Plate, string Model, BusLayout Layout, int Rows, string[] Amenities);

internal sealed record RouteSeed(string CompanySlug, int DistanceKm, (string StationCode, int Minutes)[] Stops)
{
    public string Code => $"{Stops[0].StationCode}-{Stops[^1].StationCode}";

    /// <summary>Aynı güzergâhın ters yönü: duraklar ters sırada, dakikalar toplam süreden çıkarılarak.</summary>
    public RouteSeed Reverse()
    {
        var total = Stops[^1].Minutes;
        return this with { Stops = [.. Stops.Reverse().Select(s => (s.StationCode, total - s.Minutes))] };
    }
}

internal sealed record ScheduleSeed(
    string CompanySlug,
    string RouteCode,
    TimeOnly DepartureLocal,
    string Plate,
    decimal BasePrice,
    decimal SingleSeatSurcharge);
