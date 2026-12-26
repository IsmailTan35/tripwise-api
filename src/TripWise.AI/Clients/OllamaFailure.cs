using OllamaSharp.Models.Exceptions;
using TripWise.Application.Common.Ai;

namespace TripWise.AI.Clients;

/// <summary>Ollama istemcisinin fırlatabildiği altyapı hatalarını tek tipe (<see cref="AiUnavailableException"/>) çevirir.</summary>
internal static class OllamaFailure
{
    /// <summary>
    /// Hata "sunucuya ulaşılamadı / sunucu isteği karşılayamadı" türünden mi? Çağıranın kendi iptali
    /// (istemci bağlantıyı kesti) bu sayılmaz; o, olduğu gibi yukarı çıkar.
    /// </summary>
    public static bool IsUnavailable(Exception exception, CancellationToken callerToken) => exception switch
    {
        // Bağlantı reddi, DNS hatası, 5xx.
        HttpRequestException => true,

        // HttpClient zaman aşımı TaskCanceledException olarak gelir; çağıran iptal etmediyse zaman aşımıdır.
        OperationCanceledException => !callerToken.IsCancellationRequested,

        // Sunucu yanıt verdi ama hata döndü (ör. model yüklü değil, bellek yetmedi).
        OllamaException or ResponseError => true,

        // Yanıt akışı yarıda kesildi.
        IOException => true,

        _ => false,
    };

    public static AiUnavailableException Wrap(Exception exception, string operation, string model) =>
        new($"Ollama {operation} çağrısı başarısız oldu (model: {model}): {exception.Message}", exception);
}
