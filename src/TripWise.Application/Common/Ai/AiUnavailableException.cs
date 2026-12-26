namespace TripWise.Application.Common.Ai;

/// <summary>
/// Model sunucusuna (Ollama) ulaşılamadığında ya da sunucu isteği yerine getiremediğinde fırlatılır: bağlantı
/// reddi, zaman aşımı, yüklü olmayan model. AI istemci sarmalayıcıları sağlayıcıya özgü hataları bu tek tipe çevirir;
/// böylece üst katmanlar (arama, cevap üretme, asistan) HTTP ya da Ollama ayrıntısını bilmeden 503 dönebilir.
/// </summary>
public sealed class AiUnavailableException : Exception
{
    public AiUnavailableException()
    {
    }

    public AiUnavailableException(string message)
        : base(message)
    {
    }

    public AiUnavailableException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
