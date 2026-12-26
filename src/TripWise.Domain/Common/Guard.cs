namespace TripWise.Domain.Common;

/// <summary>Kurucu ve fabrika metotlarında tekrar eden girdi denetimleri.</summary>
internal static class Guard
{
    public static string NotBlank(string? value, string field)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new DomainException("required", $"{field} boş olamaz.");
        }

        return value.Trim();
    }

    public static Guid NotEmpty(Guid value, string field)
    {
        if (value == Guid.Empty)
        {
            throw new DomainException("required", $"{field} boş olamaz.");
        }

        return value;
    }

    public static decimal NotNegative(decimal value, string field)
    {
        if (value < 0)
        {
            throw new DomainException("out_of_range", $"{field} negatif olamaz.");
        }

        return value;
    }

    public static DateTime Utc(DateTime value, string field)
    {
        // Zamanlar UTC saklanır; yerel ya da türü belirsiz bir DateTime sessizce kabul edilmez.
        if (value.Kind != DateTimeKind.Utc)
        {
            throw new DomainException("not_utc", $"{field} UTC olmalıdır.");
        }

        return value;
    }
}
