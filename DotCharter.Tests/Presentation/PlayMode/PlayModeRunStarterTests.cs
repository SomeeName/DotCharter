using DotCharter.Presentation.Screens.PlayMode;

namespace DotCharter.Tests.Presentation.PlayMode;

/// <summary><see cref="RunStarter" /> without a play-mode view model: the countdown, the run start, a refused start,
/// the retry-from-section start point and the end watch.</summary>
public sealed class PlayModeRunStarterTests
{
    [Fact]
    public void TheCountdown_CountsThreeTwoOne_ThenStartsTheRunAndTheEndWatch()
    {
        var rig = new RunTestRig();

        rig.Starter.BeginCountdown();
        Assert.Equal(PlayModeScreen.Countdown, rig.Navigator.CurrentScreen);
        Assert.Equal("3", rig.Starter.CountdownLabel);
        Assert.Equal(3, rig.Starter.CountdownPips.Count);
        rig.CountDown();

        Assert.Equal("Go!", rig.Starter.CountdownLabel);
        Assert.False(rig.IsRunning(RunTestRig.CountdownStep));
        Assert.Equal(PlayModeScreen.Playing, rig.Navigator.CurrentScreen);
        Assert.True(rig.Live.IsActive);
        Assert.True(rig.Starter.IsRunApplied);
        Assert.True(rig.Starter.IsEndWatchRunning);
        Assert.Equal(["seek 0", "editor surface", "live on", "rock disarmed", "crowd armed", "first-note count-in 0", "play",
            "rearm completion"],
            rig.Log.Where(l => !l.StartsWith("listen-back", StringComparison.Ordinal) && !l.StartsWith("tone", StringComparison.Ordinal)));
    }

    [Fact]
    public void ARefusedStart_LandsOnGetReadyWithTheReason_AndNeverPlays()
    {
        var rig = new RunTestRig();
        rig.Live.RefusesToStart = true;

        rig.Starter.BeginCountdown();
        rig.CountDown();

        Assert.Equal(PlayModeScreen.TuningCheck, rig.Navigator.CurrentScreen);
        Assert.Contains("play surface", rig.Log);
        Assert.Contains("refused: no input", rig.Log);
        Assert.DoesNotContain("play", rig.Log);
        Assert.False(rig.Starter.IsEndWatchRunning);
    }

    [Fact]
    public void ARetryFromASection_StartsThere_AndOnlyOnce()
    {
        var rig = new RunTestRig();

        rig.Starter.BeginCountdown(60_000);
        rig.CountDown();
        var retry = rig.Log.Single(l => l.StartsWith("seek ", StringComparison.Ordinal));
        rig.Starter.EndRun();
        rig.Log.Clear();
        rig.Starter.BeginGameplay();

        Assert.NotEqual("seek 0", retry);
        Assert.Equal("seek 0", rig.Log.Single(l => l.StartsWith("seek ", StringComparison.Ordinal)));
    }

    [Fact]
    public void EndRun_StopsTheWatch_AndPutsTheRunsSettingsBack()
    {
        var rig = new RunTestRig();
        rig.StartRun();
        Assert.Equal(0.8, rig.Transport.PlaybackSpeed, 3);

        rig.Starter.EndRun();

        Assert.False(rig.Starter.IsEndWatchRunning);
        Assert.False(rig.Starter.IsRunApplied);
        Assert.Equal(1.0, rig.Transport.PlaybackSpeed, 3);
    }

    [Fact]
    public void TheEndWatch_CompletesTheSongOnceThePlayheadPassesTheEnd()
    {
        var rig = new RunTestRig();
        rig.StartRun();
        rig.State.TotalAudioLengthMs = 1000;
        rig.State.CurrentTimeMs = 500;

        rig.Timers[RunTestRig.EndWatchStep].Tick();
        Assert.Empty(rig.Log);

        rig.State.CurrentTimeMs = 1000;
        rig.Audio.SeekTo(1000);
        rig.Timers[RunTestRig.EndWatchStep].Tick();

        Assert.Equal(["complete song", "stop"], rig.Log);
        Assert.False(rig.Starter.IsEndWatchRunning);
    }
}
