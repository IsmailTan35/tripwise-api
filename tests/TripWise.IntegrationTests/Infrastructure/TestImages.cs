namespace TripWise.IntegrationTests.Infrastructure;

/// <summary>Container images used by the tests; the same versions as docker-compose.yml.</summary>
internal static class TestImages
{
    public const string SqlServer = "mcr.microsoft.com/mssql/server:2025-latest";
    public const string Redis = "redis:7-alpine";
}
