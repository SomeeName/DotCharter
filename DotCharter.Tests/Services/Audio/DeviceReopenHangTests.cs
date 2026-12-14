using System.Reflection;
using DotCharter.Tone.Audio;

namespace DotCharter.Tests.Services.Audio;

/// <summary>
///     A device reopen started a quarter second after an ASIO driver reset never returned from the
///     driver. It held the device watchdog, the audio dispose waited on it, and the closed app never
///     exited. These pin the three managed guards: the reopen waits for the device to settle, it
///     runs with a deadline, and a dispose that finds a native call stuck leaves the engine alone
///     and says so.
/// </summary>
public sealed class DeviceReopenHangTests
{
    private static readonly AudioDeviceProbe Lost = new(
        DesiredDevicePresent: true, EngineAlive: false, EngineOnDesiredDevice: false, TopologyChanged: false);

    private static readonly AudioDeviceProbe Back = new(
        DesiredDevicePresent: true, EngineAlive: false, EngineOnDesiredDevice: false, TopologyChanged: true);

    [Fact]
    public void The_reopen_waits_for_the_device_to_be_seen_on_several_probes()
    {
        var sm = new AudioDeviceRecoveryStateMachine(
            debounceTicks: DeviceReopenGuard.ReplugSettleProbes, cooldownTicks: 15, deadRetryTicks: 30);
        Assert.Equal(AudioDeviceRecoveryAction.ReportLost, sm.Tick(Lost));

        // The ASIO name never leaves the list, so the very next probe already "sees" it.
        for (var i = 1; i < DeviceReopenGuard.ReplugSettleProbes; i++)
            Assert.Equal(AudioDeviceRecoveryAction.None, sm.Tick(Back));
        Assert.Equal(AudioDeviceRecoveryAction.AttemptRecovery, sm.Tick(Back));
    }

    [Fact]
    public void The_settle_is_at_least_two_seconds_of_probes() =>
        Assert.True(DeviceReopenGuard.ReplugSettleProbes >= 3,
            "The first probe sees an ASIO device 'back' a fraction of a second after a reset.");

    [Fact]
    public void A_native_call_that_never_returns_is_given_up_on()
    {
        using var release = new ManualResetEventSlim();
        try
        {
            var call = BoundedNativeCall.Run(() =>
            {
                release.Wait();
                return 1;
            }, TimeSpan.FromMilliseconds(50), "test reopen");

            Assert.False(call.Completed);
        }
        finally
        {
            release.Set();
        }
    }

    [Fact]
    public void A_native_call_that_returns_hands_back_its_result_and_its_exception()
    {
        var call = BoundedNativeCall.Run(() => 42, TimeSpan.FromSeconds(60), "test reopen");
        Assert.True(call.Completed);
        Assert.Equal(42, call.Result);

        Assert.Throws<InvalidOperationException>(() =>
            BoundedNativeCall.Run<int>(() => throw new InvalidOperationException("driver"), TimeSpan.FromSeconds(60), "test"));
    }

    [Fact]
    public void A_dispose_that_finds_the_watchdog_stuck_reports_the_native_call_left_running()
    {
        var svc = new JuceAudioPlaybackService(FakeLocalization.English());
        svc.ReopenGuard.WatchdogDrainBudget = TimeSpan.FromMilliseconds(20);
        var watchdog = typeof(JuceAudioPlaybackService).GetField("_watchdog", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(svc);
        var busy = typeof(AudioDeviceWatchdog).GetField("_watchdogBusy", BindingFlags.NonPublic | BindingFlags.Instance)!;
        busy.SetValue(watchdog, 1); // a tick stuck inside the driver

        svc.Dispose();

        Assert.True(svc.TeardownLeftNativeCallRunning);
    }

    [Fact]
    public void An_abandoned_reopen_is_reported_by_the_dispose()
    {
        var svc = new JuceAudioPlaybackService(FakeLocalization.English());
        svc.ReopenGuard.MarkAbandoned();

        svc.Dispose();

        Assert.True(svc.TeardownLeftNativeCallRunning);
    }

    [Fact]
    public void A_normal_dispose_reports_nothing_left_running()
    {
        var svc = new JuceAudioPlaybackService(FakeLocalization.English());

        svc.Dispose();

        Assert.False(svc.TeardownLeftNativeCallRunning);
    }
}
