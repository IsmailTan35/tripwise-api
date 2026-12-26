using System.Text.Json;
using System.Text.Json.Serialization;

namespace TripWise.AI.Rag;

/// <summary>
/// The structured output requested from the model. The schema is sent to Ollama in the <c>format</c> field; the server
/// constrains generation to match this schema, so even a small model returns valid JSON.
/// </summary>
internal sealed record RagModelReply(
    [property: JsonPropertyName("answerable")] bool Answerable,
    [property: JsonPropertyName("answer")] string? Answer,
    [property: JsonPropertyName("sources")] IReadOnlyList<int>? Sources)
{
    // The field order was chosen by measurement: Ollama has the schema filled in order. With "answerable" first the model makes
    // the decision before writing the answer. When the order was reversed ("answer" first) the model first made up an answer and then approved it;
    // correct refusals on unanswerable questions dropped from 11/11 to 5/11 (eval/reports/rag-eval-20261226-1427.md).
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

    /// <summary>Parses the model text; returns null if it is not valid JSON or the answer text is empty.</summary>
    public static RagModelReply? TryParse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        // Some models wrap the JSON in a ```json ... ``` fence; the span between the first '{' and the last '}' is taken.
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
