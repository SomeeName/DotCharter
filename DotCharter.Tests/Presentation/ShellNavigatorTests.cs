using DotCharter.Presentation.Contracts.Shell;
using DotCharter.Presentation.Navigation;
using DotCharter.Presentation.Screens.PlayMode;
using DotCharter.Presentation.Shared;

namespace DotCharter.Tests.Presentation;

/// <summary>The shell's top-level surface and Play Mode's launch, driven without building the shell (#1765).</summary>
public sealed class ShellNavigatorTests
{
    private sealed class PresentationFlag : IGameplayPresentationSwitch
    {
        public bool IsGameplayPresentation { get; set; }
    }

    [Fact]
    public void EachSurfaceRaisesItsSwitchBeforeItsFlag()
    {
        using var navigator = new ShellNavigator(new SettingsSession());
        var order = new List<string>();
        navigator.SurfaceChanged += surface => order.Add($"switch {surface}");
        navigator.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ShellNavigator.IsHomeVisible)) order.Add("flag");
        };

        navigator.Show(ShellDestination.Home);

        Assert.True(navigator.IsHomeVisible);
        Assert.False(navigator.IsChartEditorVisible);
        Assert.Equal(ShellDestination.Home, navigator.CurrentSurface);
        Assert.Equal(["switch Home", "flag"], order);
    }

    [Fact]
    public void TheSettingsSessionIsOpenExactlyWhileSettingsShows()
    {
        var settings = new SettingsSession();
        using var navigator = new ShellNavigator(settings);

        navigator.OpenSettingsCommand.Execute(null);
        Assert.True(settings.IsOpen);

        navigator.Show(ShellDestination.Library);
        Assert.False(settings.IsOpen);
    }

    [Fact]
    public void ClosingSettingsFromInsideReturnsToTheChart()
    {
        var settings = new SettingsSession();
        using var navigator = new ShellNavigator(settings);
        var closed = 0;
        navigator.SettingsClosed += () => closed++;
        navigator.OpenSettings();

        settings.IsOpen = false;

        Assert.Equal(1, closed);
        Assert.True(navigator.IsChartEditorVisible);
    }

    [Fact]
    public void TheLibraryDoorRescansWhenTheLibraryAlreadyShows()
    {
        using var navigator = new ShellNavigator(new SettingsSession());
        var reopened = 0;
        navigator.LibraryReopened += () => reopened++;

        navigator.OpenSongBrowserCommand.Execute(null);
        Assert.Equal(0, reopened);
        navigator.OpenSongBrowserCommand.Execute(null);

        Assert.True(navigator.IsSongBrowserVisible);
        Assert.Equal(1, reopened);
    }

    [Fact]
    public async Task ASongIsPreparedBeforePlayModeShows()
    {
        using var navigator = new ShellNavigator(new SettingsSession());
        var seen = new List<string>();
        var steps = new PlayModeLaunchSteps((key, arrangement) =>
        {
            seen.Add($"open {key}/{arrangement} on {navigator.CurrentSurface}");
            return Task.CompletedTask;
        }, () => Task.CompletedTask, () => { }, () => { });
        var launch = new PlayModeLaunch(navigator, null!, steps, new PresentationFlag(), new FakeAppLogger());

        await launch.PlaySongAsync("song", "Lead");

        Assert.Equal(["open song/Lead on Chart"], seen);
        Assert.True(navigator.IsPlayModeVisible);
    }

    [Fact]
    public async Task StemsForPlayRefreshGetReadyAfterTheSeparation()
    {
        using var navigator = new ShellNavigator(new SettingsSession());
        var seen = new List<string>();
        var steps = new PlayModeLaunchSteps((_, _) => Task.CompletedTask,
            () => { seen.Add("separate"); return Task.CompletedTask; }, () => seen.Add("refresh"), () => { });
        var launch = new PlayModeLaunch(navigator, null!, steps, new PresentationFlag(), new FakeAppLogger());

        await launch.SeparateStemsForPlayAsync();

        Assert.Equal(["separate", "refresh"], seen);
    }

    [Fact]
    public void ARunPresentsInTheEditorAndTheHudEndsOnlyAPresentedRun()
    {
        using var navigator = new ShellNavigator(new SettingsSession());
        var flag = new PresentationFlag();
        var ended = 0;
        var steps = new PlayModeLaunchSteps((_, _) => Task.CompletedTask, () => Task.CompletedTask, () => { }, () => ended++);
        var launch = new PlayModeLaunch(navigator, null!, steps, flag, new FakeAppLogger());

        launch.EndGameplayRunCommand.Execute(null);
        Assert.Equal(0, ended);

        launch.ShowEditorSurface();
        Assert.True(navigator.IsChartEditorVisible);
        Assert.True(flag.IsGameplayPresentation);
        launch.EndGameplayRunCommand.Execute(null);
        Assert.Equal(1, ended);

        launch.GoHome();
        Assert.True(navigator.IsHomeVisible);
        Assert.False(flag.IsGameplayPresentation);
    }
}
