namespace TripWise.IntegrationTests.Knowledge;

/// <summary>
/// Gerçek Ollama sunucusu (ve <c>bge-m3</c>, <c>gemma3:4b</c> modelleri) gerektiren testler. Varsayılan
/// <c>dotnet test</c> koşusunda ve CI'da atlanır; açmak için ortam değişkeni verilir:
/// <code>$env:TRIPWISE_OLLAMA_TESTS = "1"; dotnet test --project tests/TripWise.IntegrationTests</code>
/// </summary>
// Attribute: TypeScript'teki dekoratör gibi; [OllamaFact] yazılan metot, aşağıdaki kurucunun ayarladığı Skip ile atlanır.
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
