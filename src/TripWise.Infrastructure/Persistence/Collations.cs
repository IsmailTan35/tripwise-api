namespace TripWise.Infrastructure.Persistence;

internal static class Collations
{
    /// <summary>
    /// Büyük/küçük harf ve aksan duyarsız karşılaştırma: "izmir", "Izmir" ve "İzmir" eşittir; "eskisehir",
    /// "Eskişehir"i bulur. Kullanıcının ya da dil modelinin Türkçe karakterleri atladığı aramalar için.
    /// </summary>
    public const string CaseAndAccentInsensitive = "Latin1_General_100_CI_AI";
}
