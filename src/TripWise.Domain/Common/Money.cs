namespace TripWise.Domain.Common;

/// <summary>Money-related constants. Amounts are stored as decimal(10,2); the only currency is TRY.</summary>
public static class Money
{
    public const string DefaultCurrency = "TRY";

    public static decimal Round(decimal amount) => Math.Round(amount, 2, MidpointRounding.AwayFromZero);
}
