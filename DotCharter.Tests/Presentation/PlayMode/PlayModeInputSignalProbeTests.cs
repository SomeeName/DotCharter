using DotCharter.Presentation.Screens.PlayMode;

namespace DotCharter.Tests.Presentation.PlayMode;

/// <summary><see cref="InputSignalProbe" /> on a hand-driven tick: the level bar,
/// the dead-input flag after ~3 s of silence, and start/stop.</summary>
public sealed class PlayModeInputSignalProbeTests
{
    private float _peak;
    private Action? _tick;
    private int _scheduled;
    private int _disposed;

    private InputSignalProbe Create() =>
        new(() => _peak, (period, tick) =>
        {
            Assert.Equal(TimeSpan.FromMilliseconds(200), period);
            _scheduled++;
            _tick = tick;
            return new Stopper(() => _disposed++);
        });

    [Fact]
    public void Tick_MapsThePeakOntoAReadableBar()
    {
        var probe = Create();
        probe.Start();
        _peak = 0.0625f;

        _tick!();

        Assert.Equal(0.5, probe.InputSignalLevel, 6);
    }

    [Fact]
    public void SixteenSilentTicks_FlagTheInputMissing_ASoundClearsIt()
    {
        var probe = Create();
        probe.Start();
        for (var i = 0; i < 15; i++) _tick!();
        Assert.False(probe.IsInputSignalMissing);

        _tick!();
        Assert.True(probe.IsInputSignalMissing);

        _peak = 0.1f;
        _tick!();
        Assert.False(probe.IsInputSignalMissing);
    }

    [Fact]
    public void StartTwice_SchedulesOnce_StopDisposesAndClearsTheFlag()
    {
        var probe = Create();
        probe.Start();
        probe.Start();
        Assert.Equal(1, _scheduled);
        for (var i = 0; i < 16; i++) _tick!();

        probe.Stop();
        probe.Stop();

        Assert.Equal(1, _disposed);
        Assert.False(probe.IsRunning);
        Assert.False(probe.IsInputSignalMissing);
    }

    [Fact]
    public void ARestart_CountsSilenceAfresh()
    {
        var probe = Create();
        probe.Start();
        for (var i = 0; i < 10; i++) _tick!();
        probe.Stop();

        probe.Start();
        for (var i = 0; i < 10; i++) _tick!();

        Assert.False(probe.IsInputSignalMissing);
    }

    private sealed class Stopper(Action onDispose) : IDisposable
    {
        public void Dispose() => onDispose();
    }
}
