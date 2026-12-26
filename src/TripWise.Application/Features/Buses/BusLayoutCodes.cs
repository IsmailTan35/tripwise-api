using TripWise.Domain.Companies;

namespace TripWise.Application.Features.Buses;

/// <summary>
/// How the seat layout is written in the API: "2+1" and "2+2". Instead of the enum name (<c>TwoPlusOne</c>) the notation
/// used by passengers and the UI is returned; the UI's <c>BusLayout</c> type is these two values as well.
/// </summary>
public static class BusLayoutCodes
{
    public const string TwoPlusOne = "2+1";
    public const string TwoPlusTwo = "2+2";

    public static string ToCode(BusLayout layout) => layout == BusLayout.TwoPlusOne ? TwoPlusOne : TwoPlusTwo;

    // "out" parameter: the method returns both success (bool) and the value; the same pattern as int.TryParse.
    public static bool TryParse(string? code, out BusLayout layout)
    {
        switch (code?.Trim())
        {
            case TwoPlusOne:
                layout = BusLayout.TwoPlusOne;
                return true;
            case TwoPlusTwo:
                layout = BusLayout.TwoPlusTwo;
                return true;
            default:
                layout = default;
                return false;
        }
    }
}
