using System.Text.Json;
using System.Text.Json.Serialization;

namespace TripWise.AI.Rag;

/// <summary>
/// Modelden istenen yapılandırılmış çıktı. Şema, Ollama'ya <c>format</c> alanıyla gönderilir; sunucu üretimi bu
/// şemaya uyacak biçimde kısıtlar, böylece küçük model de geçerli JSON döner.
/// </summary>
internal sealed record RagModelReply(
    [property: JsonPropertyName("answerable")] bool Answerable,
    [property: JsonPropertyName("answer")] string? Answer,
    [property: JsonPropertyName("sources")] IReadOnlyList<int>? Sources)
{
    // Alan sırası ölçülerek seçildi: Ollama şemayı sırayla doldurtur. "answerable" önce gelince model kararı cevabı
    // yazmadan verir. Sıra ters çevrildiğinde (önce "answer") model önce bir cevap uydurup sonra onu onayladı;
    // cevaplanamaz sorularda doğru reddetme 11/11'den 5/11'e düştü (eval/reports/rag-eval-20261226-1427.md).
    public static readonly JsonElement Schema = JsonDocument.Parse(
        """
        {
          "type": "object",
          "properties": {
            "answerable": { "type": "boolean" },
            "answer": { "type": "string" },
            "sources": { "type": "array", "items": { "type": "integer" } }
          },
          "required": ["answerable", "answer", "sources"]
        }
        """).RootElement.Clone();

    /// <summary>Model metnini çözer; geçerli JSON değilse ya da cevap metni boşsa null döner.</summary>
    public static RagModelReply? TryParse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        // Bazı modeller JSON'u ```json ... ``` çitine sarar; ilk '{' ile son '}' arası alınır.
        var start = text.IndexOf('{', StringComparison.Ordinal);
        var end = text.LastIndexOf('}');

        if (start < 0 || end <= start)
        {
            return null;
        }

        try
        {
            var reply = JsonSerializer.Deserialize<RagModelReply>(text[start..(end + 1)]);
            return string.IsNullOrWhiteSpace(reply?.Answer) ? null : reply;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
