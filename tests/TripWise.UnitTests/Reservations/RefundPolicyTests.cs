using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Configuration;
using TripWise.Application.Features.Reservations;
using TripWise.UnitTests.Knowledge;

namespace TripWise.UnitTests.Reservations;

/// <summary>
/// Refund rates. The tests check not constants in code but the <c>appsettings.json</c> file the application actually
/// reads; they also verify that the same numbers appear in the policy documents (the text the assistant reads to the user).
/// </summary>
public sealed partial class RefundPolicyTests
{
    private static readonly DateTime Departure = new(2026, 12, 30, 18, 0, 0, DateTimeKind.Utc);

    private static readonly RefundPolicyOptions Options = LoadOptions();

    [Theory]
    // Poyraz: ≥12 hours no deduction; under 12 hours, ≥2 hours 20%; under 2 hours no refund.
    [InlineData("poyraz", 720, 0)]
    [InlineData("poyraz", 12, 0)]
    [InlineData("poyraz", 11.999, 20)]
    [InlineData("poyraz", 2, 20)]
    [InlineData("poyraz", 1.999, 100)]
    [InlineData("poyraz", 0.01, 100)]
    // Ege Yıldızı: ≥24 hours 10%; under 24 hours, ≥6 hours 30%; under 6 hours no refund.
    [InlineData("ege-yildizi", 720, 10)]
    [InlineData("ege-yildizi", 24, 10)]
    [InlineData("ege-yildizi", 23.999, 30)]
    [InlineData("ege-yildizi", 6, 30)]
    [InlineData("ege-yildizi", 5.999, 100)]
    // Bozkır: ≥24 hours no deduction; under 24 hours, ≥3 hours 15%; under 3 hours no refund.
    [InlineData("bozkir", 720, 0)]
    [InlineData("bozkir", 24, 0)]
    [InlineData("bozkir", 23.999, 15)]
    [InlineData("bozkir", 3, 15)]
    [InlineData("bozkir", 2.999, 100)]
    public void Every_threshold_in_the_policy_documents_is_applied(string company, double hoursBeforeDeparture, int expectedDeductionPercent)
    {
        var policy = Options.Find(company);
        Assert.NotNull(policy);

        var quote = RefundCalculator.Quote(policy, 1000m, Departure, Departure - TimeSpan.FromHours(hoursBeforeDeparture));

        Assert.Equal(expectedDeductionPercent, quote.DeductionPercent);
        Assert.Equal(expectedDeductionPercent * 10m, quote.DeductionAmount);
        Assert.Equal(1000m - (expectedDeductionPercent * 10m), quote.RefundAmount);
    }

    [Fact]
    public void Departed_trip_is_never_refunded()
    {
        var policy = Options.Find("poyraz")!;

        Assert.Equal(0m, RefundCalculator.Quote(policy, 800m, Departure, Departure).RefundAmount);
        Assert.Equal(0m, RefundCalculator.Quote(policy, 800m, Departure, Departure.AddHours(3)).RefundAmount);
    }

    [Fact]
    public void Deduction_is_rounded_to_kurus_and_refund_plus_deduction_equals_the_paid_amount()
    {
        var policy = Options.Find("bozkir")!;

        // 15% of 333.33 TL = 49.9995 → 50.00.
        var quote = RefundCalculator.Quote(policy, 333.33m, Departure, Departure.AddHours(-10));

        Assert.Equal(50.00m, quote.DeductionAmount);
        Assert.Equal(283.33m, quote.RefundAmount);
        Assert.Equal(333.33m, quote.DeductionAmount + quote.RefundAmount);
    }

    [Fact]
    public void Company_without_a_configured_policy_has_no_refund_rule_unless_a_default_is_given()
    {
        Assert.Null(Options.Find("bilinmeyen-firma"));

        var withDefault = new RefundPolicyOptions { Default = new RefundPolicy { Tiers = [new RefundTier { MinHoursBeforeDeparture = 48, DeductionPercent = 50 }] } };

        Assert.Equal(50m, RefundCalculator.Quote(withDefault.Find("bilinmeyen-firma")!, 100m, Departure, Departure.AddHours(-72)).DeductionPercent);
    }

    [Theory]
    [InlineData("poyraz")]
    [InlineData("ege-yildizi")]
    [InlineData("bozkir")]
    public void Configured_tiers_match_the_numbers_written_in_the_policy_document(string company)
    {
        var path = Path.Combine(PolicyCorpus.PoliciesDirectory, $"{company}-iade-iptal.md");
        var section = CancellationSection().Match(File.ReadAllText(path)).Groups["body"].Value;
        var bullets = section.Split('\n').Select(line => line.Trim()).Where(line => line.StartsWith("- ", StringComparison.Ordinal)).ToList();

        // "… X saat veya daha fazla varsa: kesintisiz iade" or "… %Y kesinti" → (X, Y).
        var documented = bullets
            .Select(line => (Line: line, Threshold: ThresholdPhrase().Match(line)))
            .Where(x => x.Threshold.Success)
            .Select(x => (
                Hours: double.Parse(x.Threshold.Groups["hours"].Value, CultureInfo.InvariantCulture),
                Percent: DeductionPhrase().Match(x.Line) is { Success: true } deduction
                    ? decimal.Parse(deduction.Groups["percent"].Value, CultureInfo.InvariantCulture)
                    : x.Line.Contains("kesintisiz", StringComparison.Ordinal) ? 0m : -1m))
            .OrderByDescending(x => x.Hours)
            .ToList();

        var configured = Options.Find(company)!.Tiers
            .Select(t => (Hours: t.MinHoursBeforeDeparture, Percent: t.DeductionPercent))
            .OrderByDescending(x => x.Hours)
            .ToList();

        Assert.NotEmpty(documented);
        Assert.Equal(documented, configured);

        // Last item: "Kalkışa Z saatten az kaldıysa: iade yapılmaz" and Z is the lowest threshold.
        var noRefund = NoRefundPhrase().Match(section);
        Assert.True(noRefund.Success);
        Assert.Equal(configured.Min(x => x.Hours), double.Parse(noRefund.Groups["hours"].Value, CultureInfo.InvariantCulture));
    }

    private static RefundPolicyOptions LoadOptions()
    {
        var appSettings = Path.Combine(PolicyCorpus.RepositoryRoot, "src", "TripWise.Api", "appsettings.json");

        return new ConfigurationBuilder()
            .AddJsonFile(appSettings, optional: false)
            .Build()
            .GetSection(RefundPolicyOptions.SectionName)
            .Get<RefundPolicyOptions>() ?? throw new InvalidOperationException("Refunds bölümü okunamadı.");
    }

    // [GeneratedRegex]: the pattern is turned into code at compile time (not interpreted at run time).
    [GeneratedRegex(@"## İptal süreleri ve kesinti oranları(?<body>.*?)(\n## |\z)", RegexOptions.Singleline)]
    private static partial Regex CancellationSection();

    [GeneratedRegex(@"(?<hours>\d+) saat veya daha fazla varsa")]
    private static partial Regex ThresholdPhrase();

    [GeneratedRegex(@"%(?<percent>\d+) kesinti")]
    private static partial Regex DeductionPhrase();

    [GeneratedRegex(@"Kalkışa (?<hours>\d+) saatten az kaldıysa: iade yapılmaz")]
    private static partial Regex NoRefundPhrase();
}
