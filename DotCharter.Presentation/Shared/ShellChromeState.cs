using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DotCharter.Presentation.Contracts.Shell;

namespace DotCharter.Presentation.Shared;

/// <summary>The shell's chrome (title bar and rail, back bar, window caption, top row) for the surface, context and run.</summary>
public sealed partial class ShellChromeState : ObservableObject
{
    private static readonly string[] DerivedNames =
        [nameof(IsShellChromeVisible), nameof(TitleBarRowHeight), nameof(IsBackBarVisible), nameof(IsWindowCaptionVisible)];

    private readonly Func<ShellDestination> _currentSurface;
    private readonly Func<bool> _inRun;
    private readonly Action<ShellDestination> _go;

    private ShellDestination _backBarSurface = ShellDestination.Home;

    /// <summary>Playing or charting; Home, the Library, Settings and the rig keep the context they were reached from.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsShellChromeVisible))]
    [NotifyPropertyChangedFor(nameof(TitleBarRowHeight))]
    [NotifyPropertyChangedFor(nameof(IsBackBarVisible))]
    [NotifyPropertyChangedFor(nameof(IsWindowCaptionVisible))]
    private ShellContext _shellContext;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsWindowCaptionVisible))]
    [NotifyPropertyChangedFor(nameof(TitleBarRowHeight))]
    private bool _isWindowFullScreen;

    public ShellChromeState(Func<ShellDestination> currentSurface, Func<bool> inRun, Action<ShellDestination> go)
    {
        _currentSurface = currentSurface;
        _inRun = inRun;
        _go = go;
    }

    /// <summary>The ONE chrome flag: title bar and rail together, or neither (<see cref="ShellPresentation.HasChrome" />).</summary>
    public bool IsShellChromeVisible => ShellPresentation.HasChrome(_currentSurface(), ShellContext, _inRun());

    public bool IsBackBarVisible => ShellPresentation.NeedsBackBar(_currentSurface(), ShellContext, _inRun());

    public bool IsWindowCaptionVisible =>
        ShellPresentation.ShowsWindowCaption(IsShellChromeVisible, IsBackBarVisible, IsWindowFullScreen);

    /// <summary>The top ROW's height, bound because a hidden control in a fixed row keeps its band.</summary>
    public double TitleBarRowHeight =>
        ShellPresentation.TopRowHeight(IsShellChromeVisible, IsBackBarVisible, IsWindowFullScreen);

    public void TrackSurface()
    {
        var surface = _currentSurface();
        if (!ShellPresentation.IsShared(surface)) _backBarSurface = surface;
        ShellContext = ShellPresentation.ContextAfter(surface, ShellContext, _inRun());
        Refresh();
    }

    public void Refresh()
    {
        foreach (var name in DerivedNames) OnPropertyChanged(name);
    }

    [RelayCommand]
    private void GoBack() => _go(_backBarSurface);
}
