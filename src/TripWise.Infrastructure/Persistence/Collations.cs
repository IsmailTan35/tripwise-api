namespace TripWise.Infrastructure.Persistence;

internal static class Collations
{
    /// <summary>
    /// Case- and accent-insensitive comparison: "izmir", "Izmir" and "İzmir" are equal; "eskisehir"
    /// finds "Eskişehir". For searches where the user or the language model drops Turkish characters.
    /// </summary>
    public const string CaseAndAccentInsensitive = "Latin1_General_100_CI_AI";
}
