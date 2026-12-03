using DotCharter.Tone.Audio;
using JuceSharp;

namespace DotCharter.Tests.Services.Audio;

/// <summary>
/// After a replug the watchdog first reopens the device on the same engine and
/// only replaces the whole engine when that does not bring the audio back
/// (#1055). Each step is a plain delegate here, so no device is needed.
/// </summary>
public sealed class DeviceReopenRecoveryTests
{
    private sealed class Steps
    {
        public JuceDeviceReopenResult Reopen { get; init; }
        public Exception? ReopenThrows { get; init; }
        public Queue<bool> CallsBack { get; init; } = new();
        public List<string> Calls { get; } = [];
        public Exception? ReportedFailure { get; private set; }

        public DeviceRecoveryPath Run() => DeviceRecoveryAttempt.Run(
            () =>
            {
                Calls.Add("reopen");
                if (ReopenThrows != null) throw ReopenThrows;
                return Reopen;
            },
            () =>
            {
                Calls.Add("check");
                return CallsBack.Dequeue();
            },
            () => Calls.Add("replace"),
            ex =>
            {
                Calls.Add("reopen failed");
                ReportedFailure = ex;
            });
    }

    [Fact]
    public void A_reopen_that_calls_back_never_replaces_the_engine()
    {
        var steps = new Steps { Reopen = JuceDeviceReopenResult.Reopened, CallsBack = new([true]) };
        Assert.Equal(DeviceRecoveryPath.ReopenedInPlace, steps.Run());
        Assert.Equal(["reopen", "check"], steps.Calls);
    }

    [Fact]
    public void A_failed_reopen_falls_back_to_the_full_replace()
    {
        var steps = new Steps { Reopen = JuceDeviceReopenResult.NotOpened, CallsBack = new([true]) };
        Assert.Equal(DeviceRecoveryPath.Replaced, steps.Run());
        // A reopen that failed is not checked: the replace runs straight away.
        Assert.Equal(["reopen", "reopen failed", "replace", "check"], steps.Calls);
    }

    [Fact]
    public void A_reopened_device_that_never_calls_back_is_not_a_recovery()
    {
        var steps = new Steps { Reopen = JuceDeviceReopenResult.Reopened, CallsBack = new([false, true]) };
        Assert.Equal(DeviceRecoveryPath.Replaced, steps.Run());
        Assert.Equal(["reopen", "check", "reopen failed", "replace", "check"], steps.Calls);
    }

    [Fact]
    public void A_reopen_that_lands_on_another_device_is_never_a_recovery()
    {
        // After a WASAPI unplug the driver falls back to the default device. The
        // saved settings still name the interface, so the check alone could call
        // the speakers a recovery; the reopen's own answer must win.
        var steps = new Steps { Reopen = JuceDeviceReopenResult.OtherDeviceOpened, CallsBack = new([true]) };
        Assert.Equal(DeviceRecoveryPath.Replaced, steps.Run());
        Assert.Equal(["reopen", "reopen failed", "replace", "check"], steps.Calls);
    }

    [Fact]
    public void A_throwing_reopen_is_reported_and_falls_back()
    {
        var boom = new ObjectDisposedException("engine");
        var steps = new Steps { ReopenThrows = boom, CallsBack = new([true]) };
        Assert.Equal(DeviceRecoveryPath.Replaced, steps.Run());
        Assert.Same(boom, steps.ReportedFailure);
    }

    [Fact]
    public void When_neither_way_calls_back_the_attempt_failed()
    {
        var steps = new Steps { Reopen = JuceDeviceReopenResult.NotOpened, CallsBack = new([false]) };
        Assert.Equal(DeviceRecoveryPath.Failed, steps.Run());
    }

    [Fact]
    public void A_reopen_clears_the_closed_mark_of_that_engine_only()
    {
        var probe = new AudioDeviceProbeBuilder(logger: null, healthyIntervalMs: 3000);
        var engine = new object();
        var other = new object();

        probe.MarkDeviceClosed(engine);
        probe.ForgetDeviceClosed(other);
        Assert.True(probe.IsMarkedClosed(engine));

        // The same engine object lives on after an in-place reopen; the mark
        // would otherwise call it dead on every probe.
        probe.ForgetDeviceClosed(engine);
        Assert.False(probe.IsMarkedClosed(engine));
    }
}
