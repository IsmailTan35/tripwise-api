namespace TripWise.IntegrationTests.Knowledge;

/// <summary>
/// Tests that require a real Ollama server (and the <c>bge-m3</c>, <c>gemma3:4b</c> models). Skipped in the default
/// <c>dotnet test</c> run and in CI; to enable them, set the environment variable:
/// <code>$env:TRIPWISE_OLLAMA_TESTS = "1"; dotnet test --project tests/TripWise.IntegrationTests</code>
/// </summary>
// Attribute: like a decorator in TypeScript; a method marked [OllamaFact] is skipped via the Skip set by the constructor below.
[AttributeUsage(AttributeTargets.Method)]
public sealed class OllamaFactAttribute : FactAttribute
{
    public const string EnvironmentVariable = "TRIPWISE_OLLAMA_TESTS";

    public OllamaFactAttribute(
        [System.Runtime.CompilerServices.CallerFilePath] string? sourceFilePath = null,
        [System.Runtime.CompilerServices.CallerLineNumber] int sourceLineNumber = -1)
        : base(sourceFilePath, sourceLineNumber)
    {
        if (Environment.GetEnvironmentVariable(EnvironmentVariable) != "1")
        {
            Skip = $"Gerçek Ollama gerektirir; çalıştırmak için {EnvironmentVariable}=1 verin.";
        }
    }
}
