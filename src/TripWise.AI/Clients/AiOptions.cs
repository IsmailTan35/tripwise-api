namespace TripWise.AI.Clients;

/// <summary>
/// "Ai" yapılandırma bölümü: model sunucusu ve model adları. Sunucu adresi ayrıca <c>OLLAMA_BASE_URL</c> ortam
/// değişkeniyle verilebilir (compose bunu kullanır) ve verilirse <see cref="OllamaBaseUrl"/> değerinin önüne geçer.
/// </summary>
public sealed class AiOptions
{
    public const string SectionName = "Ai";

    /// <summary>Yapılandırmada bölümsüz duran anahtar (ortam değişkeni adıyla aynı).</summary>
    public const string OllamaBaseUrlKey = "OLLAMA_BASE_URL";

    public string OllamaBaseUrl { get; set; } = "http://localhost:11434";

    /// <summary>Gömme modeli. Vektör boyutu veritabanı sütunuyla (vector(1024)) aynı olmalıdır.</summary>
    public string EmbeddingModel { get; set; } = "bge-m3";

    /// <summary>
    /// Varsayılan sohbet modeli. Tek çağrı için başka model, <c>ChatOptions.ModelId</c> ile seçilebilir
    /// (asistanın katmanları aynı istemciyi farklı modellerle kullanabilir).
    /// </summary>
    public string ChatModel { get; set; } = "gemma3:4b";

    public int EmbeddingTimeoutSeconds { get; set; } = 60;

    /// <summary>Soğuk başlangıçta modelin belleğe yüklenmesi de bu süreye dahildir.</summary>
    public int ChatTimeoutSeconds { get; set; } = 120;

    /// <summary>Sunucuya bağlanma süresi; Ollama kapalıysa istek bu kadar sürede 503'e döner.</summary>
    public int ConnectTimeoutSeconds { get; set; } = 5;

    /// <summary>
    /// Modelin istekten sonra bellekte kalma süresi (Ollama <c>keep_alive</c>, ör. "2m"). Boşsa sunucunun
    /// varsayılanı geçerlidir. Sunucu RagLLM ile ortak olduğu için varsayılan olarak dokunulmaz.
    /// </summary>
    public string? KeepAlive { get; set; }
}
