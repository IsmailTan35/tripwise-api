namespace TripWise.Domain.Common;

/// <summary>Para ile ilgili sabitler. Tutarlar decimal(10,2) saklanır; tek para birimi TRY'dir.</summary>
public static class Money
{
    public const string DefaultCurrency = "TRY";

    public static decimal Round(decimal amount) => Math.Round(amount, 2, MidpointRounding.AwayFromZero);
}
