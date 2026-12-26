using TripWise.AI.Assistant;
using TripWise.AI.Assistant.Tools;
using TripWise.Application.Features.Knowledge;

namespace TripWise.UnitTests.Assistant;

public sealed class AssistantPromptTests
{
    // Saturday 26 December 2026 15:40 (Türkiye) = 12:40 UTC.
    private static readonly FixedClock Clock = new(new DateTimeOffset(2026, 12, 26, 12, 40, 0, TimeSpan.Zero));

    [Fact]
    public void Prompt_states_today_with_weekday_time_and_time_zone()
    {
        var prompt = AssistantPrompt.Build(Clock);

        Assert.Contains("Europe/Istanbul", prompt, StringComparison.Ordinal);
        Assert.Contains("Şu an: 2026-12-26 Cumartesi, saat 15:40.", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void Calendar_lists_one_week_so_each_weekday_name_appears_exactly_once()
    {
        var prompt = AssistantPrompt.Build(Clock);

        Assert.Contains("- 2026-12-26 Cumartesi (bugün)", prompt, StringComparison.Ordinal);
        Assert.Contains("- 2026-12-27 Pazar (yarın)", prompt, StringComparison.Ordinal);
        Assert.Contains("- 2026-12-28 Pazartesi (öbür gün)", prompt, StringComparison.Ordinal);
        Assert.Contains("- 2026-12-29 Salı (3 gün sonra)", prompt, StringComparison.Ordinal);
        Assert.Contains("- 2027-01-01 Cuma (6 gün sonra)", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("2027-01-08", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("2027-01-02", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void Day_rolls_over_at_midnight_in_turkey_not_in_utc()
    {
        // 22:30 UTC = 01:30 the next day in Türkiye.
        var prompt = AssistantPrompt.Build(new FixedClock(new DateTimeOffset(2026, 12, 26, 22, 30, 0, TimeSpan.Zero)));

        Assert.Contains("Şu an: 2026-12-27 Pazar, saat 01:30.", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void Citation_markers_become_sources_and_are_removed_from_the_text()
    {
        PolicyChunkHit[] passages = [Hit("poyraz-bagaj.md", "Ücretsiz bagaj hakkı"), Hit("poyraz-bagaj.md", "El bagajı"), Hit("ege-yildizi-bagaj.md", "Ücretsiz bagaj hakkı")];

        var (answer, sources) = SourceCitations.Extract("Poyraz 30 kg [1], Ege Yıldızı 25 kg verir [3]. [1][3]", passages);

        Assert.Equal("Poyraz 30 kg, Ege Yıldızı 25 kg verir.", answer);
        Assert.Equal(
            [("poyraz-bagaj.md", "Ücretsiz bagaj hakkı"), ("ege-yildizi-bagaj.md", "Ücretsiz bagaj hakkı")],
            sources.Select(s => (s.FileName, s.Section)));
    }

    [Fact]
    public void Without_valid_citations_the_best_passages_are_the_sources()
    {
        PolicyChunkHit[] passages = [Hit("a.md", "Bir"), Hit("b.md", "İki"), Hit("c.md", "Üç")];

        var (answer, sources) = SourceCitations.Extract("Kesinti %20'dir [9].", passages);

        Assert.Equal("Kesinti %20'dir.", answer);
        Assert.Equal(["a.md", "b.md"], sources.Select(s => s.FileName));
    }

    [Theory]
    [InlineData("Bozkır Ekspres belgelerinde öğrenci indirimi hakkında bilgi bulunmamaktadır.")]
    [InlineData("Bu konuda elimdeki belgelerde bilgi yok.")]
    [InlineData("İlgili kural bulunamadı.")]
    public void An_answer_that_says_the_documents_have_no_information_gets_no_fallback_sources(string reply)
    {
        PolicyChunkHit[] passages = [Hit("a.md", "Bir"), Hit("b.md", "İki")];

        var (_, sources) = SourceCitations.Extract(reply, passages);

        Assert.Empty(sources);
    }

    [Fact]
    public void When_no_policy_was_searched_brackets_are_not_citations()
    {
        var (answer, sources) = SourceCitations.Extract("Boş koltuklar: [3], [7] ve [11].", []);

        Assert.Equal("Boş koltuklar: [3], [7] ve [11].", answer);
        Assert.Empty(sources);
    }

    [Theory]
    [InlineData("evening", "Evening")]
    [InlineData("EVENING", "Evening")]
    [InlineData("akşam", "Evening")]
    [InlineData("aksam", "Evening")]
    [InlineData("gece", "Night")]
    [InlineData("öğleden sonra", "Afternoon")]
    [InlineData("morning", "Morning")]
    public void Time_window_accepts_contract_values_and_turkish_words(string text, string expected)
    {
        Assert.True(SearchTripsTool.TryParseTimeWindow(text, out var window));
        Assert.Equal(expected, window.ToString());
    }

    [Fact]
    public void Time_window_rejects_unknown_values_and_treats_missing_as_no_filter()
    {
        Assert.False(SearchTripsTool.TryParseTimeWindow("öğlen arası", out _));
        Assert.False(SearchTripsTool.TryParseTimeWindow("18:00", out _));
        Assert.True(SearchTripsTool.TryParseTimeWindow(null, out var window));
        Assert.Null(window);
    }

    private static PolicyChunkHit Hit(string file, string section) =>
        new("içerik " + section, file, "Belge " + file, section, "poyraz", "baggage", 0.8, 0.8);

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
