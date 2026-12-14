using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace DotCharter.UI.ViewModels.Shell;

/// <summary>
///     The Inspector's place in the chart editor: the bottom dock (the default) or a full-height
///     panel on the right, and, at the side, its pin and slide-out.
///     <para>
///         Pinned, the panel is docked and the chart narrows. Unpinned, it is hidden until a note
///         or chord is selected, then it slides in over the chart's right side; Esc, a click on
///         empty chart space or a cleared selection slides it out again. It never slides out
///         while keyboard focus is inside it, so typing into a field is never cut off.
///     </para>
///     Pure rules: the window's <c>Layout/SideInspectorLayout</c> moves the panel and reports
///     selection, focus and the host's visibility back here.
/// </summary>
public sealed partial class SideInspectorViewModel : ObservableObject
{
    /// <summary>The side panel's floor, the same as the bottom dock's Inspector column.</summary>
    public const double MinWidthPx = 320;

    /// <summary>The side panel's width until the user drags it.</summary>
    public const double DefaultWidthPx = 460;

    private readonly Func<AppConfig> _config;
    private readonly Action _save;

    // The Inspector is shown at all: not closed, not floating, not hidden by a game run.
    private bool _hostShown = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAtBottom), nameof(IsDocked), nameof(IsOverlay), nameof(IsOverlayOpen))]
    private bool _isAtSide;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDocked), nameof(IsOverlay), nameof(IsOverlayOpen))]
    private bool _isPinned;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOverlayOpen))]
    private bool _isOpen;

    public SideInspectorViewModel(Func<AppConfig> config, Action save)
    {
        _config = config;
        _save = save;
        var cfg = config();
        _isAtSide = cfg.InspectorAtSide;
        _isPinned = cfg.SideInspectorPinned;
    }

    public bool IsAtBottom => !IsAtSide;

    /// <summary>At the side and pinned: a docked column the chart makes room for.</summary>
    public bool IsDocked => IsAtSide && IsPinned && _hostShown;

    /// <summary>At the side and unpinned: an overlay over the chart, open or slid out.</summary>
    public bool IsOverlay => IsAtSide && !IsPinned && _hostShown;

    /// <summary>The overlay is slid in.</summary>
    public bool IsOverlayOpen => IsOverlay && IsOpen;

    /// <summary>The side panel's width, never under <see cref="MinWidthPx" />.</summary>
    public double WidthPx => Math.Max(MinWidthPx, _config().SideInspectorWidth ?? DefaultWidthPx);

    /// <summary>Remembers a dragged width.</summary>
    public void RememberWidth(double widthPx)
    {
        if (!double.IsFinite(widthPx) || widthPx <= 0) return;
        _config().SideInspectorWidth = Math.Round(Math.Max(MinWidthPx, widthPx));
        _save();
    }

    /// <summary>Whether the Inspector is shown at all (closed, floating and a game run hide it).</summary>
    public void SetHostShown(bool shown)
    {
        if (_hostShown == shown) return;
        _hostShown = shown;
        if (!shown) IsOpen = false;
        OnPropertyChanged(nameof(IsDocked));
        OnPropertyChanged(nameof(IsOverlay));
        OnPropertyChanged(nameof(IsOverlayOpen));
    }

    /// <summary>
    ///     The selection changed. A selected note or chord slides the overlay in; a cleared
    ///     selection slides it out unless the user is working inside it.
    /// </summary>
    public void OnSelectionChanged(bool hasSoundSelection, bool focusInside)
    {
        if (hasSoundSelection)
        {
            if (IsOverlay) IsOpen = true;
            return;
        }
        RequestSlideOut(focusInside);
    }

    /// <summary>Esc or a click on empty chart space. True when the overlay slid out.</summary>
    public bool RequestSlideOut(bool focusInside)
    {
        if (!IsOverlayOpen || focusInside) return false;
        IsOpen = false;
        return true;
    }

    [RelayCommand]
    private void ShowAtBottom() => IsAtSide = false;

    [RelayCommand]
    private void ShowAtSide() => IsAtSide = true;

    [RelayCommand]
    private void TogglePin() => IsPinned = !IsPinned;

    partial void OnIsAtSideChanged(bool value)
    {
        IsOpen = false;
        _config().InspectorAtSide = value;
        _save();
    }

    partial void OnIsPinnedChanged(bool value)
    {
        IsOpen = false;
        _config().SideInspectorPinned = value;
        _save();
    }
}
