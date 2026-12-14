using DotCharter.Presentation.Screens.Editor;
using DotCharter.Services.Audio.LivePlay;

namespace DotCharter.Tests.Presentation.Editor;

/// <summary>
///     The Live Play view model's children (#1759): the judging settings write through to the config, the
///     scoreboard and the monitor take their part of a tick snapshot, and the practice loop's resets and count-in
///     badge behave as the HUD expects.
/// </summary>
public sealed class LivePlayCollaboratorTests
{
    [Fact]
    public void JudgingSettings_LoadFromAndSaveToTheConfig()
    {
        var config = new FakeConfigurationService();
        config.LoadAppConfig().LivePlayHitWindow = "Strict";
        var settings = new LivePlayJudgingSettings(config, new ProjectState());

        Assert.Equal(2, settings.HitWindowIndex);
        var writesBefore = config.Writes.Count;
        settings.HitWindowIndex = 0;
        settings.JudgeVibrato = true;

        Assert.Equal("Lenient", config.LoadAppConfig().LivePlayHitWindow);
        Assert.True(config.LoadAppConfig().LivePlayJudgeVibrato);
        Assert.Equal(LiveHitWindowPreset.Lenient, settings.HitWindow);
        Assert.Equal(writesBefore + 2, config.Writes.Count); // each change is saved
    }

    [Fact]
    public void Scoreboard_AppliesOnlyThePartsASnapshotCarries()
    {
        var board = new LivePlayScoreboard { LastFeedback = "Hit" };

        board.Apply(new LivePlayTickUiState { HasStats = true, Score = 1200, Streak = 7, AccuracyPercent = 87.5 });

        Assert.Equal(1200, board.Score);
        Assert.Equal(7, board.Streak);
        Assert.Equal(87.5, board.AccuracyPercent);
        Assert.Equal("Hit", board.LastFeedback); // no verdict in this snapshot

        board.Apply(new LivePlayTickUiState { HasTiming = true, TimingLate = true, TimingLabel = "LATE" });
        Assert.True(board.LastTimingIsLate);
        Assert.Equal("LATE", board.LastTimingLabel);
        Assert.Equal(1200, board.Score); // no stats in this one
    }

    [Fact]
    public void Monitor_KeepsTheLogOnlyWhileShownAndCapsTheMissList()
    {
        var monitor = new DetectionMonitorViewModel(FakeLocalization.English());
        var misses = Enumerable.Range(0, LivePlayTickWorker.MissListCap + 3).Select(i => $"m{i}").ToList();
        var ui = new LivePlayTickUiState { MissLines = misses, LogLines = [new LiveDetectionEntry("note", false, false)] };

        monitor.Apply(ui, monitorVisible: false, arrangement: null);

        Assert.Empty(monitor.DetectionLog);
        Assert.Equal(LivePlayTickWorker.MissListCap, monitor.MissedRecently.Count);
        Assert.Equal(misses[^1], monitor.MissedRecently[0]); // newest first

        monitor.Apply(ui, monitorVisible: true, arrangement: null);
        Assert.Single(monitor.DetectionLog);
    }

    [Fact]
    public void Loops_CountInBadgeFollowsTheCountAndARunStartClearsEverything()
    {
        var loops = new PracticeLoopController(new object(), new LivePlaySessionService(), new FakeAudioPlaybackService(),
            new ProjectState(), FakeLocalization.English(), new PracticeLoopHooks(() => { }, () => { }, _ => { }))
        {
            CountInRemaining = 3,
            PassSummary = "Pass 2",
            LoopActive = true,
            LoopLabel = "0:01 - 0:05"
        };

        Assert.True(loops.IsCountingIn);
        loops.ResetForRunStart();

        Assert.False(loops.IsCountingIn);
        Assert.False(loops.LoopActive);
        Assert.Equal(string.Empty, loops.PassSummary);
        Assert.Equal(string.Empty, loops.LoopLabel);
    }

    [Fact]
    public void Loops_RefuseALoopWithoutARun()
    {
        var shown = new List<string>();
        var loops = new PracticeLoopController(new object(), new LivePlaySessionService(), new FakeAudioPlaybackService(),
            new ProjectState(), FakeLocalization.English(), new PracticeLoopHooks(() => { }, () => { }, shown.Add));

        loops.SetLoopStartCommand.Execute(null);
        loops.LoopSectionAt(1000);

        Assert.False(loops.LoopStartArmed);
        Assert.False(loops.LoopActive);
        Assert.Empty(shown);
        Assert.Null(loops.BeginResumeRewind(2000));
    }
}
