namespace TripWise.IntegrationTests.Infrastructure;

/// <summary>Testlerin kullandığı konteyner imajları; docker-compose.yml ile aynı sürümler.</summary>
internal static class TestImages
{
    public const string SqlServer = "mcr.microsoft.com/mssql/server:2025-latest";
    public const string Redis = "redis:7-alpine";
}
