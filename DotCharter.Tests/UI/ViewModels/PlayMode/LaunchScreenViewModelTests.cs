using DotCharter.Presentation.Screens.PlayMode;
using DotCharter.Services.Gameplay.Profiles;
using DotCharter.Services.Gameplay.Stats;
using DotCharter.Services.Audio.LivePlay;
using DotCharter.Services.Parsing.Rscp;
using DotCharter.Tone.Infrastructure.Storage;
using DotCharter.UI.ViewModels.PlayMode;

namespace DotCharter.Tests.UI.ViewModels.PlayMode;

/// <summary>
///     The launch screen on its own, without Play Mode around it: the song it
///     opens goes out as ONE <see cref="RunRequest" />, a song that does not open
///     prints the error and hands nothing over, and its two panels close on Esc
///     only on the Start screen.
/// </summary>
public sealed class LaunchScreenViewModelTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "DotCharterTests", Guid.NewGuid().ToString("N"));
    private readonly List<RunRequest> _requests = [];
    private readonly List<string> _errors = [];
    private int _endedRuns;

    [Fact]
    public async Task ARememberedChart_GoesToTheRunSideAsOneRequestOnItsPath()
    {
        Directory.CreateDirectory(_dir);
        var path = Path.Combine(_dir, "remembered.rscp");
        File.WriteAllText(path, "");
        var state = new ProjectState();
        var (launch, navigator) = Create(state, new HomeSongNavigationTests.Session(state));

        Assert.True(await launch.OpenSongAsync(path, "Bass"));

        var request = Assert.Single(_requests);
        Assert.Equal(path, request.Song.ProjectPath);
        Assert.Equal("Bass", request.ArrangementKey);
        Assert.Same(request.Song, launch.SelectedSong);
        Assert.Equal(1, _endedRuns);
        Assert.Equal("", _errors[^1]);
        Assert.Equal(PlayModeScreen.TuningCheck, navigator.CurrentScreen);
    }

    [Fact]
    public async Task ASongThatIsNotThere_PrintsTheErrorAndHandsNothingOver()
    {
        var state = new ProjectState();
        var (launch, navigator) = Create(state, new HomeSongNavigationTests.Session(state));

        Assert.False(await launch.OpenSongAsync("lib:removed", "Lead"));

        Assert.Empty(_requests);
        Assert.Equal(FakeLocalization.English()["PlayMode_LoadFailed"], _errors[^1]);
        Assert.Equal(PlayModeScreen.SongSelect, navigator.CurrentScreen);
    }

    [Fact]
    public async Task PlayOnTheRail_OpensTheSongWithNoPathOfItsOwn()
    {
        Directory.CreateDirectory(_dir);
        var path = Path.Combine(_dir, "picked.rscp");
        File.WriteAllText(path, "");
        var state = new ProjectState();
        var (launch, navigator) = Create(state, new HomeSongNavigationTests.Session(state));

        await launch.PlaySongCommand.ExecuteAsync(PlaySongItem.FromProject(path, true, FakeLocalization.English()));

        Assert.Null(Assert.Single(_requests).ArrangementKey);
        Assert.Equal(0, _endedRuns);
        Assert.Equal(PlayModeScreen.TuningCheck, navigator.CurrentScreen);
    }

    [Fact]
    public void EscClosesALaunchPanel_OnlyOnTheStartScreen()
    {
        var state = new ProjectState();
        var (launch, navigator) = Create(state, new HomeSongNavigationTests.Session(state));
        launch.IsLaunchProfilesOpen = true;
        launch.ToggleGuestEntryCommand.Execute(null);
        Assert.False(launch.IsLaunchProfilesOpen);
        Assert.True(launch.IsGuestEntryOpen);

        navigator.CurrentScreen = PlayModeScreen.SongSelect;
        Assert.False(launch.TryCloseLaunchPanel());
        Assert.True(launch.IsGuestEntryOpen);

        navigator.CurrentScreen = PlayModeScreen.Start;
        Assert.True(launch.TryCloseLaunchPanel());
        Assert.True(launch.IsLaunchPanelClosed);
        Assert.False(launch.TryCloseLaunchPanel());
    }

    private (LaunchScreenViewModel Launch, PlayModeNavigator Navigator) Create(ProjectState state,
        DotCharter.Services.Session.IProjectSessionService session)
    {
        var loc = FakeLocalization.English();
        var logger = new FakeAppLogger();
        var config = new FakeConfigurationService();
        var profiles = new PlayerProfileService(loc, null, Path.Combine(_dir, "profiles.json"), "Tester");
        var stats = new GameplayStatsService(new PracticeProfileService(profiles, null, Path.Combine(_dir, "legacy.json")));
        var files = new ExportTargetWriter();
        var songSelect = new SongSelectViewModel(loc, new InertPsarcLibrary(), stats, config, files,
            new ChartGenreIndex(logger: logger), null);
        var navigator = new PlayModeNavigator(loc, () => "");
        var launch = new LaunchScreenViewModel(
            new LaunchServices(loc, stats, config, profiles, new FakeAudioPlaybackService(), files, session, state, logger),
            songSelect, navigator, new RunEntry(() => _endedRuns++, _requests.Add, _errors.Add), work => work(), null, null);
        return (launch, navigator);
    }

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
    }
}
