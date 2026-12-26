using TripWise.Infrastructure.Outbox;

namespace TripWise.UnitTests.BackgroundJobs;

public sealed class OutboxBackoffTests
{
    private static readonly TimeSpan Base = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan Max = TimeSpan.FromMinutes(15);

    [Theory]
    [InlineData(1, 10)]
    [InlineData(2, 20)]
    [InlineData(3, 40)]
    [InlineData(4, 80)]
    [InlineData(7, 640)]
    public void Delay_doubles_with_every_failed_attempt(int attempt, int expectedSeconds)
    {
        Assert.Equal(TimeSpan.FromSeconds(expectedSeconds), OutboxBackoff.DelayAfter(attempt, Base, Max));
    }

    [Theory]
    [InlineData(8)]
    [InlineData(30)]
    [InlineData(1000)]
    public void Delay_never_exceeds_the_cap_and_does_not_overflow(int attempt)
    {
        Assert.Equal(Max, OutboxBackoff.DelayAfter(attempt, Base, Max));
    }

    [Fact]
    public void Attempt_numbers_start_at_one()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => OutboxBackoff.DelayAfter(0, Base, Max));
    }
}
