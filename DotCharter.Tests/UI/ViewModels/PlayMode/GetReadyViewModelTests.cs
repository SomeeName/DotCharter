using DotCharter.Core.Graphics;
using DotCharter.Presentation.Screens.PlayMode;
using DotCharter.Services.Gameplay.Profiles;
using DotCharter.Services.Gameplay.Stats;
using DotCharter.Services.Audio.LivePlay;
using DotCharter.UI.ViewModels.PlayMode;

namespace DotCharter.Tests.UI.ViewModels.PlayMode;

/// <summary>
///     Get Ready on its own, without Play Mode around it: a request from the
///     front door sets the run up on the path it names (else the rail's pick),
///     the tuning check starts the countdown through its hook, and only a real
///     check records the tuning as verified.
/// </summary>
public sealed class GetReadyViewModelTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "DotCharterTests", Guid.NewGuid().ToString("N"));
    private readonly FakeConfigurationService _config = new();
    private readonly ProjectState _state = new();
    private string? _railPick;
    private int _countdowns;

    [Fact]
    public void ARequest_SetsTheRunUpOnThePathItNames()
    {
        var ready = Create();
        var song = LoadSong();

        ready.PrepareRun(new RunRequest(song, "Bass"));

        Assert.Same(song, ready.FlowSong);
        Assert.Equal(song.Title, ready.FlowSongTitle);
        Assert.Equal(2, ready.FlowArrangements.Count);
        Assert.Equal("Bass", ready.SelectedFlowArrangement!.Name);
        Assert.Same(ready.SelectedFlowArrangement.Arrangement, _state.ActiveArrangement);
    }

    [Fact]
    public void ARequestWithNoPath_OpensOnTheRailsPick()
    {
        var ready = Create();
        _railPick = "Bass";

        ready.PrepareRun(new RunRequest(LoadSong(), null));

        Assert.Equal("Bass", ready.SelectedFlowArrangement!.Name);
    }

    [Fact]
    public void ConfirmingTheTuning_RecordsItAndStartsTheCountdown_SkippingOnlyStarts()
    {
        var ready = Create();
        ready.PrepareRun(new RunRequest(LoadSong(), "Lead"));

        var before = _config.LoadAppConfig().LastVerifiedTuning;
        ready.SkipTuningCommand.Execute(null);
        Assert.Equal(1, _countdowns);
        Assert.Equal(before, _config.LoadAppConfig().LastVerifiedTuning);
        Assert.NotEqual(before, ready.SelectedFlowArrangement!.TuningLabel);

        ready.ConfirmTuningCommand.Execute(null);
        Assert.Equal(2, _countdowns);
        Assert.Equal(ready.SelectedFlowArrangement!.TuningLabel, _config.LoadAppConfig().LastVerifiedTuning);
    }

    [Fact]
    public void TheScrollSpeedSteps_StopAtTheHighwaysLimits()
    {
        var ready = Create();
        ready.RunScrollSpeed = HighwaySpeedPolicy.MaxScrollSpeed;

        ready.ScrollSpeedUpCommand.Execute(null);

        Assert.Equal(HighwaySpeedPolicy.MaxScrollSpeed, ready.RunScrollSpeed, 3);
    }

    private PlaySongItem LoadSong()
    {
        var project = new ChartProject();
        foreach (var type in new[] { ArrangementType.Lead, ArrangementType.Bass })
        {
            var arrangement = new Arrangement
            {
                Name = type.ToString(), ArrangementType = type,
                StringCount = type == ArrangementType.Bass ? 4 : 6
            };
            arrangement.Levels.Add(new ChartLevel());
            project.Arrangements.Add(arrangement);
        }
        _state.ActiveProject = project;
        _state.ActiveArrangement = project.Arrangements[0];
        return PlaySongItem.FromProject(Path.Combine(_dir, "song.rscp"), true, FakeLocalization.English());
    }

    private GetReadyViewModel Create()
    {
        var loc = FakeLocalization.English();
        var logger = new FakeAppLogger();
        var audio = new FakeAudioPlaybackService();
        var profiles = new PlayerProfileService(loc, null, Path.Combine(_dir, "profiles.json"), "Tester");
        var stats = new GameplayStatsService(new PracticeProfileService(profiles, null, Path.Combine(_dir, "legacy.json")));
        var tones = new PlaySongTonesViewModel(_config, new FakeDspTonePresetService(), loc, logger, null,
            () => new PlaySongToneContext(null, null, _state.ActiveArrangement, false), null);
        var parts = new GetReadyParts(tones, new DropTunerViewModel(_config, loc), new TuningMatchViewModel(profiles, loc),
            new GuidedTuningCheckViewModel(audio, loc), new RunBackingMix(null, new StemDuckFollower(audio), logger));
        return new GetReadyViewModel(new GetReadyServices(loc, _config, _state, stats, audio), parts,
            new PlayModeNavigator(loc, () => ""), null,
            new GetReadyHooks(null, () => { }, () => _countdowns++, () => true, () => _railPick));
    }

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
    }
}
