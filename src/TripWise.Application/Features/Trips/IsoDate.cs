using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace TripWise.Application.Features.Trips;

/// <summary>
/// The only date format the API accepts: <c>yyyy-MM-dd</c> (ISO 8601 calendar date, e.g. <c>2027-01-02</c>).
/// Conversion from text to <see cref="DateOnly"/> is done only here; both the HTTP layer and the assistant tool use it.
/// </summary>
/// <remarks>
/// Why so strict? <c>02.01.2027</c> is 2 January in Turkey and 1 February in the US format. Flexible parsing
/// (DateOnly.Parse) picks one according to the server's culture setting and silently returns the trips of the wrong day.
/// Ambiguous input must be an error.
/// </remarks>
public static class IsoDate
{
    public const string Format = "yyyy-MM-dd";

    public const string ErrorMessage = "Tarih yyyy-AA-gg biçiminde olmalıdır (ör. 2027-01-02).";

    /// <summary>
    /// ParseExact: only the given format is accepted. InvariantCulture: the result does not depend on the server's language.
    /// DateTimeStyles.None: leading/trailing whitespace is not accepted either. A day not on the calendar (30 February) is rejected.
    /// </summary>
    public static bool TryParse([NotNullWhen(true)] string? text, out DateOnly date) =>
        DateOnly.TryParseExact(text, Format, CultureInfo.InvariantCulture, DateTimeStyles.None, out date);

    public static string ToText(DateOnly date) => date.ToString(Format, CultureInfo.InvariantCulture);
}
