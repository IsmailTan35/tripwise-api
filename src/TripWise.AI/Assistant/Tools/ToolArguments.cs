using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.AI;

namespace TripWise.AI.Assistant.Tools;

/// <summary>
/// Modelin gönderdiği araç parametrelerini hoşgörülü okur. Model çıktısı güvenilmez girdidir: sayı yerine "500",
/// boolean yerine "true", boş değer yerine "" ya da "null" gelebilir. Bunlar burada tek biçime indirilir;
/// anlamsal doğrulama (tarih, şehir, firma) araçların kendisindedir.
/// </summary>
internal sealed class ToolArguments(AIFunctionArguments arguments)
{
    /// <summary>Metin değer; yoksa, boşsa ya da "null" ise null.</summary>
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

    /// <summary>Sayı: 500, 500.0, "500", "500 TL". Değer yoksa <paramref name="value"/> null ve sonuç true.</summary>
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
    /// Tam sayı listesi: [3, 4], ["3", "4"], "[3,4]", "3, 4" ya da tek sayı 3. Yinelenenler atılır. Değer yoksa ya da
    /// içinde sayı olmayan bir öğe varsa null (çağıran hatayı modele anlatır).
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
            // 14.0 gibi değerler de kabul edilir (bazı modeller tam sayıyı ondalıklı yazar); 14.5 edilmez.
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

    /// <summary>Boolean: true, "true", "evet", 1. Değer yoksa ya da tanınmıyorsa false.</summary>
    public bool GetBoolean(string name)
    {
        var text = GetString(name);
        return text is not null && (text.Equals("true", StringComparison.OrdinalIgnoreCase) || text is "1" || text.Equals("evet", StringComparison.OrdinalIgnoreCase));
    }
}
