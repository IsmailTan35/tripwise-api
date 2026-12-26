using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace TripWise.AI.Assistant.Tools;

/// <summary>
/// The result of a tool. <see cref="Json"/> is the text given to the model; <see cref="Summary"/> is the one-line
/// summary shown to the user (<c>toolCalls</c> in the response). An error is a result too: so that the model can read the error and fix
/// the parameter or ask the user, a readable JSON is returned instead of an exception.
/// </summary>
internal sealed record ToolOutput(string Json, string Summary, bool Succeeded)
{
    // UnsafeRelaxedJsonEscaping: Turkish letters are not escaped as \u015F and the like; the model reads the text as is and spends
    // fewer tokens. Since the output is not embedded in HTML, the risk in the "unsafe" name does not apply here.
    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static ToolOutput Ok(JsonObject payload, string summary) => new(payload.ToJsonString(JsonOptions), summary, true);

    /// <param name="message">The explanation the model will read: what is wrong and how to fix it.</param>
    public static ToolOutput Error(string message, string? summary = null) =>
        new(new JsonObject { ["error"] = message }.ToJsonString(JsonOptions), summary ?? $"Geçersiz çağrı: {message}", false);
}
