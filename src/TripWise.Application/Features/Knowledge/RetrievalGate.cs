namespace TripWise.Application.Features.Knowledge;

/// <summary>
/// "Bilmiyorum" kararının ilk kapısı: en iyi parçanın kosinüs benzerliği eşiğin altındaysa derlemde cevap yok
/// sayılır ve model hiç çağrılmaz. İkinci kapı istem kuralıdır (model, parçalarda cevap yoksa bunu söyler).
/// </summary>
public static class RetrievalGate
{
    /// <summary>SQL Server'ın döndürdüğü kosinüs uzaklığını (0 = aynı yön, 2 = zıt yön) benzerliğe çevirir.</summary>
    public static double ToSimilarity(double cosineDistance) => 1 - cosineDistance;

    public static bool IsAnswerable(double? bestSimilarity, double minSimilarity) =>
        bestSimilarity is { } similarity && !double.IsNaN(similarity) && similarity >= minSimilarity;
}
