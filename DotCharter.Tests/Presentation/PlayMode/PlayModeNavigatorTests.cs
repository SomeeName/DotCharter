using DotCharter.Presentation.Screens.PlayMode;

namespace DotCharter.Tests.Presentation.PlayMode;

/// <summary><see cref="PlayModeNavigator" /> without a play-mode view model:
/// the screen gates, the announcement and the order of the change event.</summary>
public sealed class PlayModeNavigatorTests
{
    private string _title = "Song A";

    private PlayModeNavigator Create() => new(FakeLocalization.English(), () => _title);

    [Fact]
    public void ItBootsOnTheLaunchScreen_WithNothingToAnnounce()
    {
        var nav = Create();

        Assert.Equal(PlayModeScreen.Start, nav.CurrentScreen);
        Assert.True(nav.IsStartScreen);
        Assert.False(nav.IsSongSelectScreen);
        Assert.Equal("", nav.ScreenAnnouncement);
    }

    [Fact]
    public void ExactlyOneGate_IsOpenOnEveryScreen()
    {
        var nav = Create();
        foreach (var screen in Enum.GetValues<PlayModeScreen>())
        {
            nav.CurrentScreen = screen;
            bool[] gates =
            [
                nav.IsStartScreen, nav.IsSongSelectScreen, nav.IsTuningCheckScreen, nav.IsCountdownScreen,
                nav.IsPlayingScreen, nav.IsPausedScreen, nav.IsFailedScreen, nav.IsResultsScreen
            ];
            Assert.Equal(1, gates.Count(g => g));
            Assert.True(gates[(int)screen], $"{screen} opens the wrong gate");
        }
    }

    [Fact]
    public void StartingARun_NamesTheSong_ResumingSaysResumed()
    {
        var nav = Create();

        nav.CurrentScreen = PlayModeScreen.Playing;
        Assert.Equal("Now playing: Song A", nav.ScreenAnnouncement);

        _title = "Song B";
        nav.CurrentScreen = PlayModeScreen.Paused;
        Assert.Equal("Paused", nav.ScreenAnnouncement);
        nav.CurrentScreen = PlayModeScreen.Playing;
        Assert.Equal("Resumed", nav.ScreenAnnouncement);

        nav.CurrentScreen = PlayModeScreen.SongSelect;
        Assert.Equal("", nav.ScreenAnnouncement);
    }

    [Fact]
    public void ScreenChanged_RunsBeforeTheGatesAreRaised()
    {
        var nav = Create();
        var order = new List<string>();
        nav.ScreenChanged += s => order.Add("changed:" + s);
        nav.PropertyChanged += (_, e) => order.Add(e.PropertyName!);

        nav.CurrentScreen = PlayModeScreen.Results;

        Assert.Contains("changed:Results", order);
        Assert.True(order.IndexOf("changed:Results") < order.IndexOf(nameof(PlayModeNavigator.CurrentScreen)));
        Assert.Contains(nameof(PlayModeNavigator.IsResultsScreen), order);
        Assert.Contains(nameof(PlayModeNavigator.IsStartScreen), order);

        order.Clear();
        nav.CurrentScreen = PlayModeScreen.Results;
        Assert.Empty(order);
    }
}
