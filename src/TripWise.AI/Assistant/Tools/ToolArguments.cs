using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.AI;

namespace TripWise.AI.Assistant.Tools;

/// <summary>
/// Reads the tool parameters sent by the model leniently. Model output is untrusted input: "500" may arrive instead of a number,
/// "true" instead of a boolean, "" or "null" instead of an empty value. These are normalized to one form here;
/// semantic validation (date, city, company) is in the tools themselves.
/// </summary>
internal sealed class ToolArguments(AIFunctionArguments arguments)
{
    /// <summary>Text value; null if missing, empty or "null".</summary>
    public string? GetString(string name)
    {
        if (!arguments.TryGetValue(name, out var value) || value is null)
        {
            return null;
        }

        var text = value switch
        {
            string s => s,
            JsonElement { ValueKind: JsonValueKind.String } element => element.GetString(),
            JsonElement { ValueKind: JsonValueKind.Null or JsonValueKind.Undefined } => null,
            JsonElement element => element.GetRawText(),
            IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
            _ => value.ToString(),
        };

        text = text?.Trim();
        return string.IsNullOrEmpty(text) || text.Equals("null", StringComparison.OrdinalIgnoreCase) ? null : text;
    }

    /// <summary>Number: 500, 500.0, "500", "500 TL". If there is no value, <paramref name="value"/> is null and the result is true.</summary>
    public bool TryGetDecimal(string name, out decimal? value)
    {
        value = null;
        var text = GetString(name);

        if (text is null)
        {
            return true;
        }

        text = text.Replace("TL", string.Empty, StringComparison.OrdinalIgnoreCase).Replace("₺", string.Empty, StringComparison.Ordinal).Trim();

        if (decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed))
        {
            value = parsed;
            return true;
        }

        return false;
    }

    /// <summary>
    /// Integer list: [3, 4], ["3", "4"], "[3,4]", "3, 4" or a single number 3. Duplicates are dropped. Null if there is no value or
    /// it contains a non-numeric item (the caller explains the error to the model).
    /// </summary>
    public IReadOnlyList<int>? GetIntegerList(string name)
    {
        if (!arguments.TryGetValue(name, out var value) || value is null)
        {
            return null;
        }

        IEnumerable<string?> parts = value switch
        {
            JsonElement { ValueKind: JsonValueKind.Array } array => array.EnumerateArray().Select(item => item.ValueKind == JsonValueKind.String ? item.GetString() : item.GetRawText()),
            JsonElement { ValueKind: JsonValueKind.String } text => Split(text.GetString()),
            JsonElement element => [element.GetRawText()],
            string text => Split(text),
            System.Collections.IEnumerable sequence => sequence.Cast<object?>().Select(item => Convert.ToString(item, CultureInfo.InvariantCulture)),
            _ => [Convert.ToString(value, CultureInfo.InvariantCulture)],
        };

        var numbers = new List<int>();

        foreach (var part in parts)
        {
            // Values such as 14.0 are accepted too (some models write integers with decimals); 14.5 is not.
            if (!decimal.TryParse(part?.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out var number) || number != decimal.Truncate(number) || number is < int.MinValue or > int.MaxValue)
            {
                return null;
            }

            if (!numbers.Contains((int)number))
            {
                numbers.Add((int)number);
            }
        }

        return numbers;

        static string[] Split(string? text) => (text ?? string.Empty).Trim('[', ']', ' ').Split([',', ' ', ';'], StringSplitOptions.RemoveEmptyEntries);
    }

    /// <summary>Boolean: true, "true", "evet", 1. False if there is no value or it is not recognized.</summary>
    public bool GetBoolean(string name)
    {
        var text = GetString(name);
        return text is not null && (text.Equals("true", StringComparison.OrdinalIgnoreCase) || text is "1" || text.Equals("evet", StringComparison.OrdinalIgnoreCase));
    }
}
