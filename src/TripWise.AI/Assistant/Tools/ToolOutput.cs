using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace TripWise.AI.Assistant.Tools;

/// <summary>
/// Bir aracın sonucu. <see cref="Json"/> modele verilen metindir; <see cref="Summary"/> kullanıcıya gösterilen
/// tek satırlık özettir (yanıttaki <c>toolCalls</c>). Hata da bir sonuçtur: model hatayı okuyup parametreyi
/// düzeltebilsin ya da kullanıcıya sorabilsin diye exception yerine anlaşılır bir JSON döner.
/// </summary>
internal sealed record ToolOutput(string Json, string Summary, bool Succeeded)
{
    // UnsafeRelaxedJsonEscaping: Türkçe harfler \u015F gibi kaçışlanmaz; model metni olduğu gibi okur ve daha az
    // belirteç harcar. Çıktı HTML'e gömülmediği için "unsafe" adındaki risk burada geçerli değildir.
    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static ToolOutput Ok(JsonObject payload, string summary) => new(payload.ToJsonString(JsonOptions), summary, true);

    /// <param name="message">Modelin okuyacağı açıklama: neyin yanlış olduğu ve nasıl düzeltileceği.</param>
    public static ToolOutput Error(string message, string? summary = null) =>
        new(new JsonObject { ["error"] = message }.ToJsonString(JsonOptions), summary ?? $"Geçersiz çağrı: {message}", false);
}
