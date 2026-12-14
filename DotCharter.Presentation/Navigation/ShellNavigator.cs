using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DotCharter.Presentation.Contracts.Shell;
using DotCharter.Presentation.Shared;

namespace DotCharter.Presentation.Navigation;

/// <summary>
///     The shell's top-level surface: which of the five tabs shows, the menu doors onto them, and keeping the
///     settings session open exactly while Settings shows. The shell reacts to <see cref="SurfaceChanged" />.
/// </summary>
public sealed partial class ShellNavigator : ObservableObject, IDisposable
{
    private readonly SettingsSession _settings;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CurrentSurface))]
    [NotifyPropertyChangedFor(nameof(IsChartEditorVisible))]
    [NotifyPropertyChangedFor(nameof(IsSongBrowserVisible))]
    [NotifyPropertyChangedFor(nameof(IsSettingsVisible))]
    [NotifyPropertyChangedFor(nameof(IsPlayModeVisible))]
    [NotifyPropertyChangedFor(nameof(IsHomeVisible))]
    private int _selectedTabIndex;

    public ShellNavigator(SettingsSession settings)
    {
        _settings = settings;
        _settings.PropertyChanged += OnSettingsSessionChanged;
    }

    /// <summary>Raised on every switch, before the visibility flags announce it.</summary>
    public event Action<ShellDestination>? SurfaceChanged;

    /// <summary>The settings session closed from inside while Settings showed; the chart editor comes back next.</summary>
    public event Action? SettingsClosed;

    /// <summary>The Library door was used while the Library already showed: it rescans.</summary>
    public event Action? LibraryReopened;

    public ShellDestination CurrentSurface => ShellTabs.SurfaceOf(SelectedTabIndex);
    public bool IsChartEditorVisible => SelectedTabIndex == ShellTabs.Chart;
    public bool IsSongBrowserVisible => SelectedTabIndex == ShellTabs.Library;
    public bool IsSettingsVisible => SelectedTabIndex == ShellTabs.Settings;
    public bool IsPlayModeVisible => SelectedTabIndex == ShellTabs.Play;
    public bool IsHomeVisible => SelectedTabIndex == ShellTabs.Home;

    public void Show(ShellDestination destination) => SelectedTabIndex = ShellTabs.TabOf(destination);

    [RelayCommand]
    public void OpenSettings() => SelectedTabIndex = ShellTabs.Settings;

    [RelayCommand]
    private void OpenPlayMode() => SelectedTabIndex = ShellTabs.Play;

    [RelayCommand]
    private void OpenSongBrowser()
    {
        if (SelectedTabIndex == ShellTabs.Library)
        {
            LibraryReopened?.Invoke();
            return;
        }

        SelectedTabIndex = ShellTabs.Library;
    }

    partial void OnSelectedTabIndexChanged(int value)
    {
        SurfaceChanged?.Invoke(CurrentSurface);
        // Leaving the Settings tab reverts the page's unsaved edits; the settings
        // shell posts that work so the destination view paints first. Arriving
        // loads every tab on the next dispatcher frame (it probes audio devices
        // and re-reads the JSON config), so the page appears without the freeze.
        _settings.IsOpen = value == ShellTabs.Settings;
    }

    private void OnSettingsSessionChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not (null or "" or nameof(SettingsSession.IsOpen))) return;
        if (_settings.IsOpen || SelectedTabIndex != ShellTabs.Settings) return;
        SettingsClosed?.Invoke();
        SelectedTabIndex = ShellTabs.Chart;
    }

    public void Dispose() => _settings.PropertyChanged -= OnSettingsSessionChanged;
}
