using DotCharter.Services.Audio.LivePlay;

namespace DotCharter.Tests.Services.Audio.LivePlay;

/// <summary>
///     The Live Play worker's dead-input and starved-reader watches: each publishes
///     only a CHANGE (null otherwise), the silence warning needs an active session,
///     and a reset forgets the previous run's counter.
/// </summary>
public sealed class LiveInputSignalWatchTests
{
    private const int Sr = 48_000;

    [Fact]
    public void FourSecondsOfZeros_InAnActiveSession_RaisesTheBannerOnce()
    {
        var watch = new LiveInputSignalWatch(new FakeAppLogger());

        Assert.Null(watch.TrackSilence(new float[LiveInputSignalWatch.SilenceWarnSamples - 1], sessionActive: true));
        Assert.True(watch.TrackSilence(new float[1], sessionActive: true));
        Assert.True(watch.IsSilent);
        // Already raised: no second flip.
        Assert.Null(watch.TrackSilence(new float[Sr], sessionActive: true));
    }

    [Fact]
    public void Zeros_WhileIdle_NeverWarn()
    {
        var watch = new LiveInputSignalWatch(new FakeAppLogger());

        Assert.Null(watch.TrackSilence(new float[2 * LiveInputSignalWatch.SilenceWarnSamples], sessionActive: false));
        Assert.False(watch.IsSilent);
    }

    [Fact]
    public void ASignal_ClearsTheBanner_AndResetsTheCounter()
    {
        var watch = new LiveInputSignalWatch(new FakeAppLogger());
        watch.TrackSilence(new float[LiveInputSignalWatch.SilenceWarnSamples], sessionActive: true);

        Assert.False(watch.TrackSilence([0f, 0.25f], sessionActive: true));
        Assert.False(watch.IsSilent);
        Assert.Equal(0, watch.SilentSamples);
        Assert.True(watch.SawAnySignal);
        Assert.Null(watch.TrackSilence([0.25f], sessionActive: true));
    }

    [Fact]
    public void ResetSilence_ForgetsThePreviousRun()
    {
        var watch = new LiveInputSignalWatch(new FakeAppLogger());
        watch.TrackSilence([1f], sessionActive: true);
        watch.TrackSilence(new float[LiveInputSignalWatch.SilenceWarnSamples], sessionActive: true);

        watch.ResetSilence();

        Assert.Equal(0, watch.SilentSamples);
        Assert.False(watch.SawAnySignal);
        Assert.False(watch.IsSilent);
        // A fresh run needs the full four seconds again.
        Assert.Null(watch.TrackSilence(new float[Sr], sessionActive: true));
    }

    [Fact]
    public void EndTick_WithoutAMonitor_ReportsNothing()
    {
        var watch = new LiveInputSignalWatch(new FakeAppLogger());

        Assert.Null(watch.EndTick(sessionActive: true));
    }

    [Fact]
    public void AStreamJump_StarvesOnce_AndLogsTheRisingEdge()
    {
        var logger = new FakeAppLogger();
        var watch = new LiveInputSignalWatch(logger);
        watch.AttachMonitor(Sr);
        watch.Monitor!.OnRead(1000, 1600);
        watch.Monitor.OnRead(50_000, 1600);

        Assert.True(watch.EndTick(sessionActive: true));
        Assert.Contains(logger.Snapshot(), e => e.Message.Contains("starved", StringComparison.Ordinal));
        // Still starved on the next clean tick: no new flip.
        watch.Monitor.OnRead(51_600, 1600);
        Assert.Null(watch.EndTick(sessionActive: true));

        watch.DetachMonitor();
        Assert.Null(watch.Monitor);
    }
}
