using DotCharter.Tone.Audio;

namespace DotCharter.Tests.Services.Audio;

/// <summary>
/// After a replug the rebuild started 10.3 s after the loss. The
/// loss path paused the song and six stems one after another (about a second
/// each on a dead device), and the state machine then waited one more probe
/// before it rebuilt. Each test pins one of those steps with plain values.
/// </summary>
public sealed class ReplugRecoveryTests
{
    private static AudioDeviceProbe Wasapi(bool present, bool alive = false, bool changed = false) =>
        new(present, alive, EngineOnDesiredDevice: alive, changed) { DeviceAdded = present && changed };

    // An unplugged ASIO interface keeps its name in the list; only the device list changes.
    private static AudioDeviceProbe Asio(bool changed = false, bool added = false) =>
        new(DesiredDevicePresent: true, EngineAlive: false, EngineOnDesiredDevice: false, changed) { DeviceAdded = added };

    [Fact]
    public void The_first_probe_that_sees_the_device_again_starts_the_rebuild()
    {
        var sm = new AudioDeviceRecoveryStateMachine();
        Assert.Equal(AudioDeviceRecoveryAction.ReportLost, sm.Tick(Wasapi(present: false, changed: true)));
        Assert.False(sm.SawDeviceReturn);
        Assert.Equal(AudioDeviceRecoveryAction.None, sm.Tick(Wasapi(present: false)));
        Assert.False(sm.SawDeviceReturn);

        Assert.Equal(AudioDeviceRecoveryAction.AttemptRecovery, sm.Tick(Wasapi(present: true, changed: true)));
        Assert.True(sm.SawDeviceReturn);
    }

    [Fact]
    public void An_asio_replug_is_seen_when_the_device_list_gains_an_entry()
    {
        var sm = new AudioDeviceRecoveryStateMachine(cooldownTicks: 15, deadRetryTicks: 30);
        // The interface's other endpoints vanishing is a change, but not a return.
        Assert.Equal(AudioDeviceRecoveryAction.ReportLost, sm.Tick(Asio(changed: true)));
        Assert.False(sm.SawDeviceReturn);
        // The fresh loss arms one attempt right away; the hardware is still out, so it fails.
        Assert.Equal(AudioDeviceRecoveryAction.AttemptRecovery, sm.Tick(Asio()));
        Assert.False(sm.SawDeviceReturn);
        sm.NotifyRecoveryFailed();
        for (var i = 0; i < 5; i++) Assert.Equal(AudioDeviceRecoveryAction.None, sm.Tick(Asio()));

        // The replug: the endpoints come back. Rebuild on this very probe.
        Assert.Equal(AudioDeviceRecoveryAction.AttemptRecovery, sm.Tick(Asio(changed: true, added: true)));
        Assert.True(sm.SawDeviceReturn);
    }

    [Fact]
    public void A_rebuild_that_was_too_early_gets_one_quick_retry_then_the_normal_backoff()
    {
        var sm = new AudioDeviceRecoveryStateMachine(cooldownTicks: 15, deadRetryTicks: 30);
        sm.Tick(Wasapi(present: false, changed: true));
        Assert.Equal(AudioDeviceRecoveryAction.AttemptRecovery, sm.Tick(Wasapi(present: true, changed: true)));
        sm.NotifyRecoveryFailed(); // the driver was not ready yet

        // No new evidence, and still a retry two probes later.
        Assert.Equal(AudioDeviceRecoveryAction.None, sm.Tick(Wasapi(present: true)));
        Assert.Equal(AudioDeviceRecoveryAction.AttemptRecovery, sm.Tick(Wasapi(present: true)));
        sm.NotifyRecoveryFailed();

        // Only one quick retry: now the full back-off and new evidence apply.
        for (var i = 0; i < 20; i++) Assert.Equal(AudioDeviceRecoveryAction.None, sm.Tick(Wasapi(present: true)));
    }

    [Fact]
    public void A_recovered_device_seen_on_a_healthy_probe_is_not_a_return()
    {
        var sm = new AudioDeviceRecoveryStateMachine();
        Assert.Equal(AudioDeviceRecoveryAction.None, sm.Tick(Wasapi(present: true, alive: true, changed: true)));
        Assert.False(sm.SawDeviceReturn);
    }

    [Theory]
    [InlineData(null, "0|A", false)]          // first scan: nothing to compare with
    [InlineData("0|A\n1|B", "0|A", false)]    // a device went away
    [InlineData("0|A", "0|A\n1|B", true)]     // a device came in
    [InlineData("", "1|B", true)]             // from an empty list
    [InlineData("0|A\n1|B", "0|A\n1|C", true)] // one out, another in
    public void The_probe_calls_a_new_entry_in_the_device_list_an_added_device(string? previous, string current, bool added) =>
        Assert.Equal(added, AudioDeviceProbeBuilder.SignatureGainedDevice(previous, current));

    [Fact]
    public void The_loss_path_pauses_every_source_at_the_same_time()
    {
        const int sources = 7; // the song and six stems
        using var allStarted = new CountdownEvent(sources);
        var sawOthers = new bool[sources];
        var pauses = new List<Action>();
        for (var i = 0; i < sources; i++)
        {
            var index = i;
            // Like a JUCE transport stop on a dead device, each pause blocks; it
            // only ends early when all the others are running alongside it.
            pauses.Add(() =>
            {
                allStarted.Signal();
                sawOthers[index] = allStarted.Wait(TimeSpan.FromSeconds(10));
            });
        }

        ParallelSourcePause.Run(pauses);

        Assert.All(sawOthers, Assert.True);
    }

    [Fact]
    public void A_pause_that_throws_does_not_stop_the_others()
    {
        var ran = 0;
        ParallelSourcePause.Run([
            () => throw new ObjectDisposedException("source"),
            () => Interlocked.Increment(ref ran),
            () => Interlocked.Increment(ref ran),
        ]);
        Assert.Equal(2, ran);
    }
}
