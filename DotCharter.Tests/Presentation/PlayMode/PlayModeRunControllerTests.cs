using DotCharter.Presentation.Screens.PlayMode;
using DotCharter.Services.Audio.LivePlay;

namespace DotCharter.Tests.Presentation.PlayMode;

/// <summary><see cref="RunController" /> without a play-mode view model: pause and resume, every exit unwinding the
/// run, the rock-meter fail-out, the results entry and the Esc walk.</summary>
public sealed class PlayModeRunControllerTests
{
    [Fact]
    public void PauseThenResume_FreezesTheFrame_ThenRewindsAndPlays()
    {
        var rig = new RunTestRig();
        rig.StartRun();

        rig.Run.PauseGameplay();
        Assert.Equal(PlayModeScreen.Paused, rig.Navigator.CurrentScreen);
        Assert.Equal(["arm song end", "pause", "clear backdrop", "freeze", "pause surface"], rig.Log);
        Assert.True(rig.Run.PausedRun.HasRun);

        rig.Log.Clear();
        rig.Run.ResumeGameplayCommand.Execute(null);

        Assert.Equal(PlayModeScreen.Playing, rig.Navigator.CurrentScreen);
        Assert.Equal(["clear backdrop", "editor surface", "rewind", "play", "rearm completion"], rig.Log);
    }

    [Fact]
    public void EveryExitFromARun_UnwindsIt()
    {
        var exits = new Action<RunController>[]
        {
            r => r.AbortToSongSelectCommand.Execute(null),
            r => r.AbortToHomeCommand.Execute(null),
            r => r.BackToSongSelectCommand.Execute(null),
            r => r.EndForProjectOpen(),
            r => r.OpenInEditorCommand.Execute(null),
        };

        foreach (var exit in exits)
        {
            var rig = new RunTestRig();
            rig.StartRun();
            rig.Run.PauseGameplay();

            exit(rig.Run);

            Assert.False(rig.Starter.IsRunApplied);
            Assert.False(rig.Starter.IsEndWatchRunning);
        }
    }

    [Fact]
    public void ARockMeterFailOut_MarksTheRunBeforeStopping_AndRetriesFromTheSection()
    {
        var rig = new RunTestRig();
        rig.Live.SectionList.Add(new LivePlaySection { Name = "Verse", StartMs = 40_000, EndMs = 80_000 });
        rig.StartRun();
        rig.State.CurrentTimeMs = 50_000;

        rig.Meters.Fail();

        Assert.Equal(PlayModeScreen.Failed, rig.Navigator.CurrentScreen);
        Assert.True(rig.Log.IndexOf("marked failed") < rig.Log.IndexOf("live off"));
        Assert.Contains("pause surface", rig.Log);
        Assert.False(rig.Starter.IsRunApplied);

        rig.Log.Clear();
        rig.Run.RetryFromFailedSectionCommand.Execute(null);
        rig.CountDown();
        Assert.NotEqual("seek 0", rig.Log.Single(l => l.StartsWith("seek ", StringComparison.Ordinal)));
    }

    [Fact]
    public void OnlyASessionThisFlowStarted_OpensTheResults()
    {
        var rig = new RunTestRig();
        var report = LivePlaySessionReportFactory();
        rig.Navigator.CurrentScreen = PlayModeScreen.SongSelect;

        rig.Live.Complete(report);
        Assert.Equal(PlayModeScreen.SongSelect, rig.Navigator.CurrentScreen);

        rig.StartRun();
        rig.Live.Complete(report);

        Assert.Equal(PlayModeScreen.Results, rig.Navigator.CurrentScreen);
        Assert.Contains("results lib:song", rig.Log);
        Assert.False(rig.Starter.IsEndWatchRunning);
    }

    [Fact]
    public void Esc_ClosesTheTopmostOpenLayer_ThenTheCountIn()
    {
        var log = new List<string>();
        var panel = new RunTestRig.FakeOverlay("panel", log);
        var rigLayer = new RunTestRig.FakeOverlay("rig", log) { IsOpen = true };
        var rig = new RunTestRig(panel, rigLayer);
        rig.Starter.BeginCountdown();

        Assert.False(rig.Run.NoOverlayOpen());
        Assert.True(rig.Run.TryCloseOverlay());
        Assert.Equal(["closed rig"], log);
        Assert.Equal(PlayModeScreen.Countdown, rig.Navigator.CurrentScreen);

        Assert.True(rig.Run.NoOverlayOpen());
        Assert.True(rig.Run.TryCloseOverlay());
        Assert.Equal(PlayModeScreen.TuningCheck, rig.Navigator.CurrentScreen);
        Assert.False(rig.IsRunning(RunTestRig.CountdownStep));
        Assert.False(rig.Run.TryCloseOverlay());
    }

    private static LivePlaySessionReport LivePlaySessionReportFactory()
    {
        var result = new LivePlaySessionResult(Score: 0, Accuracy: 1, Hits: 1, Misses: 0, TotalSounds: 1, BestStreak: 1,
            DurationSeconds: 12, SpeedPercent: 100, SongProgress: 1);
        var bests = new PracticeBests(0, 0, 0, 0);
        return new LivePlaySessionReport(result, bests, bests, WasRecorded: false, "lib:song", "Lead:Lead", []);
    }
}
