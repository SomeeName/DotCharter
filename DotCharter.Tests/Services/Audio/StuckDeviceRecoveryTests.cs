using System.Text.RegularExpressions;
using DotCharter.Tone.Audio;

namespace DotCharter.Tests.Services.Audio;

/// <summary>
/// under heavy load an ASIO USB interface got stuck after a burst of
/// under-runs. The device stayed open, the driver never asked for a reset, and the
/// app kept running against a dead stream. These pin the three steps with plain
/// values and an injected clock: notice the stopped callback, reopen with a capped
/// number of retries, and let a success or the user's Retry clear the state.
/// </summary>
public sealed class StuckDeviceRecoveryTests
{
    private static readonly object Engine = new();
    private const long Stopped = AudioCallbackSilenceDetector.StoppedMs;

    // --- 1. An open device whose callback stopped is noticed within 500 ms.

    [Fact]
    public void A_running_callback_that_stops_on_an_open_device_is_reported_once()
    {
        var d = new AudioCallbackSilenceDetector();
        Assert.False(d.Observe(Engine, 48000, clockValid: true, 1000, nowMs: 0));
        Assert.False(d.Observe(Engine, 48000, clockValid: true, 1096, nowMs: 20));
        // The stream gets stuck: the rate stays published, the clock stops.
        Assert.False(d.Observe(Engine, 48000, clockValid: true, 1096, nowMs: 20 + Stopped - 1));
        Assert.True(d.Observe(Engine, 48000, clockValid: true, 1096, nowMs: 20 + Stopped));
        Assert.False(d.Observe(Engine, 48000, clockValid: true, 1096, nowMs: 20 + Stopped + 20));
        Assert.True(Stopped <= 500, "the issue asks for about 500 ms without callbacks");
    }

    [Fact]
    public void A_clock_that_turns_unreadable_on_an_open_device_counts_as_stopped()
    {
        var d = new AudioCallbackSilenceDetector();
        d.Observe(Engine, 48000, clockValid: true, 1000, nowMs: 0);
        d.Observe(Engine, 48000, clockValid: true, 1096, nowMs: 20);
        Assert.True(d.Observe(Engine, 48000, clockValid: false, 0, nowMs: 20 + Stopped));
    }

    [Fact]
    public void A_callback_that_runs_again_is_watched_again()
    {
        var d = new AudioCallbackSilenceDetector();
        d.Observe(Engine, 48000, clockValid: true, 1000, nowMs: 0);
        d.Observe(Engine, 48000, clockValid: true, 1096, nowMs: 20);
        Assert.True(d.Observe(Engine, 48000, clockValid: true, 1096, nowMs: 20 + Stopped));
        // The reopen worked: the clock moves, and a second stop is a second report.
        Assert.False(d.Observe(Engine, 48000, clockValid: true, 5000, nowMs: 2000));
        Assert.True(d.Observe(Engine, 48000, clockValid: true, 5000, nowMs: 2000 + Stopped));
    }

    [Fact]
    public void A_clock_that_never_ran_a_closed_device_or_a_new_engine_is_no_evidence()
    {
        var d = new AudioCallbackSilenceDetector();
        // One reading only: nothing proves the callback was running.
        Assert.False(d.Observe(Engine, 48000, clockValid: true, 1000, nowMs: 0));
        Assert.False(d.Observe(Engine, 48000, clockValid: true, 1000, nowMs: 10 * Stopped));

        // A closed device is the closed-device detector's case, and resets this one.
        d.Observe(Engine, 48000, clockValid: true, 2000, nowMs: 20_000);
        d.Observe(Engine, 0, clockValid: true, 2000, nowMs: 20_020);
        Assert.False(d.Observe(Engine, 48000, clockValid: true, 2000, nowMs: 20_040 + Stopped));

        // A new engine starts fresh.
        d.Observe(Engine, 48000, clockValid: true, 3000, nowMs: 30_000);
        d.Observe(Engine, 48000, clockValid: true, 3096, nowMs: 30_020);
        Assert.False(d.Observe(new object(), 48000, clockValid: true, 3096, nowMs: 30_020 + Stopped));
    }

    // --- 2. The loss leads to a reopen; failed reopens are capped; success and Retry clear the state.

    // A stuck device keeps its name in the list and the engine reads as dead.
    private static readonly AudioDeviceProbe StuckProbe = new(
        DesiredDevicePresent: true, EngineAlive: false, EngineOnDesiredDevice: false, TopologyChanged: false);

    private static AudioDeviceRecoveryStateMachine AppMachine() =>
        new(debounceTicks: 3, cooldownTicks: 15, deadRetryTicks: 30, maxFailedAttempts: 2);

    // Ticks until the machine asks for an attempt; returns how many ticks that took, or -1.
    private static int TicksUntilAttempt(AudioDeviceRecoveryStateMachine m, int maxTicks)
    {
        for (var i = 1; i <= maxTicks; i++)
            if (m.Tick(StuckProbe) == AudioDeviceRecoveryAction.AttemptRecovery) return i;
        return -1;
    }

    [Fact]
    public void A_stuck_device_is_reported_lost_and_reopened_after_a_short_settle()
    {
        var m = AppMachine();
        Assert.Equal(AudioDeviceRecoveryAction.ReportLost, m.Tick(StuckProbe));
        // No replug is needed: the device is still listed, so the reopen follows the settle wait.
        Assert.Equal(3, TicksUntilAttempt(m, 10));
        m.NotifyRecoverySucceeded();
        Assert.Equal(AudioDeviceRecoveryState.Healthy, m.State);
        Assert.False(m.GaveUp);
    }

    [Fact]
    public void Failed_reopens_are_capped_and_then_only_a_replug_or_Retry_tries_again()
    {
        var m = AppMachine();
        m.Tick(StuckProbe);
        for (var attempt = 1; attempt <= 2; attempt++)
        {
            Assert.True(TicksUntilAttempt(m, 200) > 0, $"attempt {attempt} never started");
            Assert.False(m.GaveUp);
            m.NotifyRecoveryFailed();
        }
        Assert.True(m.GaveUp);

        // No more timed retries, however long the engine stays dead.
        Assert.Equal(-1, TicksUntilAttempt(m, 1000));

        // The user's Retry starts one on the very next check and starts the count over.
        m.RequestRetry();
        Assert.Equal(1, TicksUntilAttempt(m, 1));
        Assert.False(m.GaveUp);
        m.NotifyRecoverySucceeded();
        Assert.Equal(AudioDeviceRecoveryState.Healthy, m.State);
    }

    [Fact]
    public void After_giving_up_a_replug_still_starts_an_attempt()
    {
        var m = AppMachine();
        m.Tick(StuckProbe);
        for (var attempt = 1; attempt <= 2; attempt++)
        {
            TicksUntilAttempt(m, 200);
            m.NotifyRecoveryFailed();
        }
        Assert.True(m.GaveUp);
        // The back-off ends, then the interface's endpoints come back.
        for (var i = 0; i < 20; i++) m.Tick(StuckProbe);
        var replug = StuckProbe with { TopologyChanged = true, DeviceAdded = true };
        var action = m.Tick(replug);
        for (var i = 0; i < 3 && action != AudioDeviceRecoveryAction.AttemptRecovery; i++) action = m.Tick(StuckProbe);
        Assert.Equal(AudioDeviceRecoveryAction.AttemptRecovery, action);
    }

    [Fact]
    public void Retry_does_nothing_while_healthy()
    {
        var m = AppMachine();
        m.RequestRetry();
        var alive = new AudioDeviceProbe(true, true, true, false);
        Assert.Equal(AudioDeviceRecoveryAction.None, m.Tick(alive));
        Assert.Equal(AudioDeviceRecoveryState.Healthy, m.State);
    }

    // --- 3. The stuck-device and Retry paths reach the same recovery, and so the same state replay.

    [Fact]
    public void A_stopped_callback_and_the_users_Retry_both_run_the_watchdogs_recovery()
    {
        var source = File.ReadAllText(PlaybackServiceSourceFiles.All()
            .Single(f => f.EndsWith("AudioDeviceWatchdog.cs", StringComparison.Ordinal)));

        // The health monitor's stop report marks the engine dead and runs a check.
        var report = Body(source, "internal void OnEngineReportedDeviceClosed(");
        Assert.Contains("_probe.MarkDeviceClosed(engine)", report);
        Assert.Contains("WatchdogTick()", report);

        // Retry arms the machine and runs a check.
        var retry = Body(source, "internal void RetryDeviceRecovery(");
        Assert.Contains("_recovery.RequestRetry()", retry);
        Assert.Contains("WatchdogTick()", retry);

        // The attempt reopens in place, else rebuilds through the normal apply, whose
        // replay of every bus and seat setting EngineRebuildStateReplayTests pins.
        Assert.Contains("ReplaceEngineForRecovery(cfg)", Body(source, "private void AttemptDeviceRecovery("));
        Assert.Contains("_link.RebuildEngine(cfg)", Body(source, "private void ReplaceEngineForRecovery("));
        // …and the service wires that rebuild to the forced full apply.
        Assert.Contains("cfg => ApplyAudioConfiguration(cfg, forceEngineReplace: true",
            File.ReadAllText(PlaybackServiceSourceFiles.All()
                .Single(f => f.EndsWith("JuceAudioPlaybackService.cs", StringComparison.Ordinal))));
        // The reopen in place keeps the engine and refreshes what followed the device.
        Assert.Contains("AfterDeviceChangedInPlace(engine)", Body(source, "private JuceDeviceReopenResult TryReopenDeviceInPlace("));
    }

    private static string Body(string source, string signature)
    {
        var start = source.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(start >= 0, $"'{signature}' is gone from the watchdog");
        var open = source.IndexOf('{', start);
        var depth = 0;
        for (var i = open; i < source.Length; i++)
        {
            if (source[i] == '{') depth++;
            else if (source[i] == '}' && --depth == 0) return source[open..(i + 1)];
        }
        return Regex.Replace(source[open..], @"\s+", " ");
    }
}
