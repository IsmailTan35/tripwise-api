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

    /// <summary>Boolean: true, "true", "evet", 1. Değer yoksa ya da tanınmıyorsa false.</summary>
    public bool GetBoolean(string name)
    {
        var text = GetString(name);
        return text is not null && (text.Equals("true", StringComparison.OrdinalIgnoreCase) || text is "1" || text.Equals("evet", StringComparison.OrdinalIgnoreCase));
    }
}
