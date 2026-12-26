using System.Collections.Immutable;
using System.Text.Json;
using Microsoft.Extensions.AI;
using TripWise.AI.Assistant.Tools;

namespace TripWise.UnitTests.Assistant;

/// <summary>Model output is untrusted input: the same seat list can arrive in many different shapes.</summary>
public sealed class ToolArgumentsTests
{
    public static TheoryData<object?, int[]?> SeatLists => new()
    {
        { JsonDocument.Parse("[14, 15]").RootElement, [14, 15] },
        { JsonDocument.Parse("""["14", "15"]""").RootElement, [14, 15] },
        { JsonDocument.Parse("[14.0]").RootElement, [14] },
        { JsonDocument.Parse("14").RootElement, [14] },
        { JsonDocument.Parse("\"[14,15]\"").RootElement, [14, 15] },
        { "14, 15", [14, 15] },
        { ImmutableArray.Create(14, 15), [14, 15] },
        { new List<object?> { 14L, "15" }, [14, 15] },
        { 14, [14] },

        // A repeated number counts once.
        { JsonDocument.Parse("[14, 14, 15]").RootElement, [14, 15] },

        // A non-numeric item: the list is not accepted at all (holding half of it would mean reserving the wrong seat).
        { JsonDocument.Parse("""[14, "cam kenarı"]""").RootElement, null },
        { JsonDocument.Parse("[14.5]").RootElement, null },
        { "ön taraf", null },
        { null, null },
    };

    [Theory]
    [MemberData(nameof(SeatLists))]
    public void Integer_lists_are_read_tolerantly_but_never_guessed(object? value, int[]? expected)
    {
        var arguments = new ToolArguments(new AIFunctionArguments { ["seat_numbers"] = value });

        Assert.Equal(expected, arguments.GetIntegerList("seat_numbers"));
    }

    [Fact]
    public void A_missing_list_is_null()
    {
        Assert.Null(new ToolArguments([]).GetIntegerList("seat_numbers"));
    }
}
