// Play Mode's screen state: which screen is up, the Is*Screen flags the markup binds and the screen-reader announcement.

using CommunityToolkit.Mvvm.ComponentModel;
using DotCharter.Localization;

namespace DotCharter.Presentation.Screens.PlayMode;

/// <summary>Owns <see cref="CurrentScreen" />, the eight <c>Is*Screen</c> gates and the
/// screen-reader announcement. What a screen change does belongs to <see cref="ScreenChanged" />.</summary>
public sealed partial class PlayModeNavigator : ObservableObject
{
    private readonly ILocalizationService _localization;
    private readonly Func<string> _songTitle;
    private PlayModeScreen _announcedFrom = PlayModeScreen.Start;

    public PlayModeNavigator(ILocalizationService localization, Func<string> songTitle)
    {
        _localization = localization;
        _songTitle = songTitle;
    }

    /// <summary>Raised after <see cref="CurrentScreen" /> changes, before its
    /// property-change notifications, with the new screen.</summary>
    public event Action<PlayModeScreen>? ScreenChanged;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsStartScreen))]
    [NotifyPropertyChangedFor(nameof(IsSongSelectScreen))]
    [NotifyPropertyChangedFor(nameof(IsTuningCheckScreen))]
    [NotifyPropertyChangedFor(nameof(IsCountdownScreen))]
    [NotifyPropertyChangedFor(nameof(IsPlayingScreen))]
    [NotifyPropertyChangedFor(nameof(IsPausedScreen))]
    [NotifyPropertyChangedFor(nameof(IsFailedScreen))]
    [NotifyPropertyChangedFor(nameof(IsResultsScreen))]
    private PlayModeScreen _currentScreen = PlayModeScreen.Start;

    /// <summary>What a screen reader hears about the run; the highway itself is invisible to UIA.</summary>
    [ObservableProperty] private string _screenAnnouncement = "";

    partial void OnCurrentScreenChanged(PlayModeScreen value)
    {
        UpdateAnnouncement(value);
        ScreenChanged?.Invoke(value);
    }

    private void UpdateAnnouncement(PlayModeScreen screen)
    {
        var from = _announcedFrom;
        _announcedFrom = screen;
        ScreenAnnouncement = screen switch
        {
            PlayModeScreen.Playing when from == PlayModeScreen.Paused => _localization["PlayMode_Announce_Resumed"],
            PlayModeScreen.Playing => string.Format(_localization["PlayMode_Announce_Playing"], _songTitle()),
            PlayModeScreen.Paused => _localization["PlayMode_Announce_Paused"],
            PlayModeScreen.Countdown => _localization["PlayMode_Announce_Countdown"],
            PlayModeScreen.Failed => _localization["PlayMode_Announce_Failed"],
            PlayModeScreen.Results => _localization["PlayMode_Announce_Finished"],
            _ => ""
        };
    }

    public bool IsStartScreen => CurrentScreen == PlayModeScreen.Start;
    public bool IsSongSelectScreen => CurrentScreen == PlayModeScreen.SongSelect;
    public bool IsTuningCheckScreen => CurrentScreen == PlayModeScreen.TuningCheck;
    public bool IsCountdownScreen => CurrentScreen == PlayModeScreen.Countdown;
    public bool IsPlayingScreen => CurrentScreen == PlayModeScreen.Playing;
    public bool IsPausedScreen => CurrentScreen == PlayModeScreen.Paused;
    public bool IsFailedScreen => CurrentScreen == PlayModeScreen.Failed;
    public bool IsResultsScreen => CurrentScreen == PlayModeScreen.Results;
}
