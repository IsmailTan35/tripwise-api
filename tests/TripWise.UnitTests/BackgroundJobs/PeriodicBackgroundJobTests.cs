using Microsoft.Extensions.Logging.Abstractions;
using TripWise.Infrastructure.BackgroundJobs;

namespace TripWise.UnitTests.BackgroundJobs;

/// <summary>The shared loop of the background jobs: one round's error does not stop the job (or the process).</summary>
public sealed class PeriodicBackgroundJobTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_failing_round_is_logged_and_the_job_keeps_running()
    {
        using var job = new ScriptedJob(round => round <= 3 ? throw new InvalidOperationException("veritabanı yok") : false);

        await job.StartAsync(Ct);
        await job.WaitForRoundsAsync(6);

        // The first three rounds threw; the job still ran the fourth and later rounds and its task is still alive.
        Assert.True(job.Rounds >= 6);
        Assert.False(job.ExecuteTask!.IsCompleted);

        await job.StopAsync(Ct);

        // Shutdown is normal: the task ended successfully, not with an error (no exception that would bring down the host escaped).
        Assert.True(job.ExecuteTask.IsCompletedSuccessfully);
    }

    [Fact]
    public async Task Disabled_job_never_runs()
    {
        using var job = new ScriptedJob(_ => false, enabled: false);

        await job.StartAsync(Ct);
        await job.ExecuteTask!.WaitAsync(Ct);

        Assert.Equal(0, job.Rounds);
    }

    [Fact]
    public async Task A_round_that_reports_more_work_is_repeated_without_waiting_for_the_next_tick()
    {
        // The interval is one hour: the second tick does not arrive during the test. The first three rounds say "there is more work".
        using var job = new ScriptedJob(round => round < 4, interval: TimeSpan.FromHours(1));

        await job.RunTickAsync(Ct);

        Assert.Equal(4, job.Rounds);
    }

    [Fact]
    public async Task A_tick_stops_draining_after_a_bounded_number_of_rounds()
    {
        // A job that always says "there is more work" does not loop forever; on reaching the round limit it defers to the next tick.
        using var job = new ScriptedJob(_ => true, interval: TimeSpan.FromHours(1));

        await job.RunTickAsync(Ct);

        Assert.Equal(20, job.Rounds);
    }

    private sealed class ScriptedJob(Func<int, bool> script, bool enabled = true, TimeSpan? interval = null)
        : PeriodicBackgroundJob(TimeProvider.System, NullLogger.Instance)
    {
        private int _rounds;

        public int Rounds => Volatile.Read(ref _rounds);

        protected override string JobName => "scripted";

        protected override bool Enabled => enabled;

        protected override TimeSpan Interval => interval ?? TimeSpan.FromMilliseconds(15);

        protected override Task<bool> RunOnceAsync(CancellationToken cancellationToken) =>
            Task.FromResult(script(Interlocked.Increment(ref _rounds)));

        public async Task WaitForRoundsAsync(int rounds)
        {
            var deadline = DateTime.UtcNow.AddSeconds(10);

            while (Rounds < rounds)
            {
                Assert.True(DateTime.UtcNow < deadline, $"İş 10 saniyede {rounds} tur atmadı (atılan: {Rounds}).");
                await Task.Delay(10, Ct);
            }
        }
    }
}
