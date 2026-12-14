using DotCharter.UI.Diagnostics;

namespace DotCharter.Tests.UI;

/// <summary>
///     A closed DotCharter once stayed alive after its clean shutdown, held the AI apps pipe and
///     grew native memory to 80 GB. The exit watchdog ends such a process. These tests drive its
///     policy and its loop with a fake clock, so no test waits for real time.
/// </summary>
public sealed class ExitWatchdogTests
{
    private static ExitWatchdogPolicy Policy(long startedMs = 1_000) =>
        new(startedMs, shutdownBudgetMs: 120_000, exitGraceMs: 10_000);

    [Fact]
    public void A_shutdown_still_inside_its_budget_waits()
    {
        var policy = Policy();

        Assert.Equal(ExitWatchdogVerdict.Wait, policy.Decide(1_000 + 119_999));
    }

    [Fact]
    public void A_shutdown_that_overruns_its_budget_is_ended()
    {
        var policy = Policy();

        Assert.Equal(ExitWatchdogVerdict.ShutdownOverran, policy.Decide(1_000 + 120_000));
    }

    [Fact]
    public void A_finished_shutdown_gets_only_the_short_grace()
    {
        var policy = Policy();
        policy.MarkShutdownFinished(5_000);

        Assert.Equal(ExitWatchdogVerdict.Wait, policy.Decide(5_000 + 9_999));
        Assert.Equal(ExitWatchdogVerdict.ExitDidNotFollow, policy.Decide(5_000 + 10_000));
    }

    [Fact]
    public void The_grace_never_extends_past_the_shutdown_budget()
    {
        var policy = Policy();
        policy.MarkShutdownFinished(1_000 + 115_000);

        Assert.Equal(ExitWatchdogVerdict.ExitDidNotFollow, policy.Decide(1_000 + 120_000));
    }

    [Fact]
    public void The_loop_sleeps_until_the_policy_says_end_and_ends_once()
    {
        var now = 0L;
        var sleeps = 0;
        var verdicts = new List<ExitWatchdogVerdict>();
        var policy = new ExitWatchdogPolicy(0, shutdownBudgetMs: 120_000, exitGraceMs: 10_000);
        policy.MarkShutdownFinished(0);

        ExitWatchdog.RunLoop(policy, () => now, ms => { sleeps++; now += ms; }, verdicts.Add);

        Assert.Equal([ExitWatchdogVerdict.ExitDidNotFollow], verdicts);
        Assert.Equal(10_000 / ExitWatchdog.PollMs, sleeps);
    }

    [Fact]
    public void The_loop_stops_without_ending_anything_when_cancelled()
    {
        var now = 0L;
        var verdicts = new List<ExitWatchdogVerdict>();
        var policy = new ExitWatchdogPolicy(0, shutdownBudgetMs: 120_000, exitGraceMs: 10_000);
        policy.Cancel();

        ExitWatchdog.RunLoop(policy, () => now, ms => now += ms, verdicts.Add);

        Assert.Empty(verdicts);
    }

    [Fact]
    public void The_step_log_writes_one_line_per_step_with_its_duration()
    {
        var now = 100L;
        var lines = new List<string>();
        var steps = new ShutdownStepLog(() => now, lines.Add);

        steps.Run("release AI apps", () => now += 3);
        steps.Run("audio", () => now += 65_000);

        Assert.Equal(
            ["Shutdown step 'release AI apps' took 3 ms.", "Shutdown step 'audio' took 65000 ms."],
            lines);
        Assert.Equal("release AI apps 3 ms, audio 65000 ms", steps.Summary());
    }

    [Fact]
    public void The_step_log_names_the_step_that_never_returned()
    {
        var now = 0L;
        var steps = new ShutdownStepLog(() => now, null);
        steps.Run("audio", () => now += 7);
        // A step that is still running when the watchdog reads the summary.
        steps.Begin("container");
        now += 30_000;

        Assert.Equal("audio 7 ms, container still running after 30000 ms", steps.Summary());
    }

    [Fact]
    public void A_throwing_step_is_logged_and_does_not_stop_the_next_one()
    {
        var now = 0L;
        var lines = new List<string>();
        var steps = new ShutdownStepLog(() => now, lines.Add);

        steps.Run("config", () => throw new InvalidOperationException("disk gone"));
        steps.Run("audio", () => { });

        Assert.Equal(2, lines.Count);
        Assert.Contains("disk gone", lines[0], StringComparison.Ordinal);
        Assert.Equal("Shutdown step 'audio' took 0 ms.", lines[1]);
    }

    [Fact]
    public void The_report_lists_the_steps_and_the_busiest_threads()
    {
        var threads = new[]
        {
            new ExitWatchdogThread(10, "Wait", "UserRequest", 5),
            new ExitWatchdogThread(11, "Running", null, 90_000),
        };

        var text = ExitWatchdog.Describe(ExitWatchdogVerdict.ExitDidNotFollow, "audio 7 ms", threads);

        Assert.Contains("audio 7 ms", text, StringComparison.Ordinal);
        Assert.Contains("2 thread(s)", text, StringComparison.Ordinal);
        // Busiest first: a native thread spinning after shutdown shows at the front.
        Assert.True(text.IndexOf("#11", StringComparison.Ordinal) < text.IndexOf("#10", StringComparison.Ordinal));
    }
}
