namespace TripWise.IntegrationTests.Infrastructure;

/// <summary>
/// Tüm entegrasyon test sınıfları bu koleksiyondadır: konteynerler ve uygulama bir kez başlar, sınıflar sırayla
/// çalışır (aynı veritabanını paylaştıkları için paralel değil). Yeni test sınıfına
/// <c>[Collection(IntegrationTestGroup.Name)]</c> ekleyin ve kurucudan <see cref="TripWiseApiFactory"/> alın.
/// </summary>
[CollectionDefinition(Name)]
public sealed class IntegrationTestGroup : ICollectionFixture<TripWiseApiFactory>
{
    public const string Name = "integration";
}
