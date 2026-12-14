using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DotCharter.UI.Input;
using DotCharter.UI.ViewModels.Shell;

namespace DotCharter.UI.Layout;

/// <summary>
///     Puts the Inspector where <see cref="SideInspectorViewModel" /> says: the one <c>BottomDock</c>
///     moves between the bottom split and the full-height <c>SideInspectorHost</c> on the right.
///     Pinned, the host is a docked column the chart makes room for; unpinned, it overlays the
///     chart's right side and slides by its <see cref="TranslateTransform" /> only, so it stays
///     built and a slide costs no layout. Showing it never moves keyboard focus.
/// </summary>
public sealed class SideInspectorLayout
{
    /// <summary>How long a slide in or out takes.</summary>
    public static readonly TimeSpan SlideDuration = TimeSpan.FromMilliseconds(120);

    /// <summary>The chart keeps at least this much width beside a pinned panel.</summary>
    public const double MinChartWidthPx = 400;

    private const double SplitterPx = 6;

    private readonly Window _window;
    private readonly MainWindowViewModel _vm;
    private readonly SideInspectorViewModel _side;
    private readonly Grid _split;
    private readonly Border _host;
    private readonly Panel _slot;
    private readonly Grid _bottomGrid;
    private readonly Control _dock;
    private readonly GridSplitter _splitter;
    private readonly Control? _chart;
    private readonly TranslateTransform _slide = new();
    private readonly Transitions _slideTransitions;
    private DispatcherTimer? _hideTimer;

    private SideInspectorLayout(Window window, MainWindowViewModel vm, Grid split, Border host, Panel slot,
        Grid bottomGrid, Control dock, GridSplitter splitter)
    {
        _window = window;
        _vm = vm;
        _side = vm.Panels.SideInspector;
        _split = split;
        _host = host;
        _slot = slot;
        _bottomGrid = bottomGrid;
        _dock = dock;
        _splitter = splitter;
        _chart = window.FindControl<Control>("MainChartRenderer");
        _slideTransitions =
        [
            new DoubleTransition { Property = TranslateTransform.XProperty, Duration = SlideDuration, Easing = new CubicEaseOut() }
        ];
        _slide.Transitions = _slideTransitions;
        _host.RenderTransform = _slide;
    }

    /// <summary>Wires the side Inspector into <paramref name="window" />; null when its markup is missing.</summary>
    public static SideInspectorLayout? Attach(Window window, MainWindowViewModel vm)
    {
        if (window.FindControl<Grid>("EditorSideSplitGrid") is not { ColumnDefinitions.Count: 3 } split ||
            window.FindControl<Border>("SideInspectorHost") is not { } host ||
            window.FindControl<Panel>("SideInspectorDockSlot") is not { } slot ||
            window.FindControl<Grid>("InspectorSplitGrid") is not { } bottomGrid ||
            window.FindControl<Control>("BottomDock") is not { } dock ||
            window.FindControl<GridSplitter>("SideInspectorSplitter") is not { } splitter)
        {
            return null;
        }
        var layout = new SideInspectorLayout(window, vm, split, host, slot, bottomGrid, dock, splitter);
        layout.Bind();
        return layout;
    }

    private void Bind()
    {
        _vm.Panels.PropertyChanged += OnShellChanged;
        _side.PropertyChanged += OnSideChanged;
        _vm.ChartEditor.Selection.SelectionChanged += OnSelectionChanged;
        _window.AddHandler(InputElement.KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
        _chart?.AddHandler(InputElement.PointerReleasedEvent, OnChartPointerReleased, RoutingStrategies.Bubble, true);
        _splitter.DragCompleted += OnSplitterDragCompleted;
        _split.SizeChanged += OnSplitSizeChanged;
        _window.Closed += OnWindowClosed;
        SyncHostShown();
        Apply();
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        _vm.Panels.PropertyChanged -= OnShellChanged;
        _side.PropertyChanged -= OnSideChanged;
        _vm.ChartEditor.Selection.SelectionChanged -= OnSelectionChanged;
        _hideTimer?.Stop();
    }

    private void OnShellChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(EditorPanelLayout.IsInspectorVisible) or nameof(EditorPanelLayout.IsInspectorFloating)) SyncHostShown();
    }

    private void OnSideChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(SideInspectorViewModel.IsAtSide) or nameof(SideInspectorViewModel.IsDocked)
            or nameof(SideInspectorViewModel.IsOverlayOpen))
        {
            Apply();
        }
    }

    private void SyncHostShown() => _side.SetHostShown(_vm.Panels.IsInspectorVisible && !_vm.Panels.IsInspectorFloating);

    /// <summary>Moves the dock, sizes the side columns and slides the host to match the view model.</summary>
    public void Apply()
    {
        MoveDock(_side.IsAtSide ? _slot : _bottomGrid);
        var columns = _split.ColumnDefinitions;
        if (_side.IsDocked)
        {
            columns[1].Width = new GridLength(SplitterPx);
            columns[2].Width = new GridLength(FittedWidth());
            columns[2].MinWidth = SideInspectorViewModel.MinWidthPx;
            // The splitter stops where the chart would go under its floor.
            columns[0].MinWidth = MinChartWidthPx;
            Grid.SetColumn(_host, 2);
            Grid.SetColumnSpan(_host, 1);
            _host.Width = double.NaN;
            _host.HorizontalAlignment = HorizontalAlignment.Stretch;
        }
        else
        {
            columns[1].Width = new GridLength(0);
            columns[2].MinWidth = 0;
            columns[2].Width = new GridLength(0);
            columns[0].MinWidth = 0;
            Grid.SetColumn(_host, 0);
            Grid.SetColumnSpan(_host, 3);
            _host.Width = FittedWidth();
            _host.HorizontalAlignment = HorizontalAlignment.Right;
        }
        Slide();
    }

    // The preferred width, narrowed (never widened) so the chart keeps its floor.
    private double FittedWidth()
    {
        var width = _side.WidthPx;
        var room = _split.Bounds.Width - SplitterPx - MinChartWidthPx;
        return _split.Bounds.Width > 0 ? Math.Max(SideInspectorViewModel.MinWidthPx, Math.Min(width, room)) : width;
    }

    private void MoveDock(Panel target)
    {
        if (ReferenceEquals(_dock.Parent, target)) return;
        (_dock.Parent as Panel)?.Children.Remove(_dock);
        // Back at the bottom it goes in first, under the floating card and the preview, as in the markup.
        if (ReferenceEquals(target, _bottomGrid)) target.Children.Insert(0, _dock);
        else target.Children.Add(_dock);
    }

    private void Slide()
    {
        _hideTimer?.Stop();
        if (_side.IsDocked)
        {
            SetSlideNow(0);
            _host.IsVisible = true;
            return;
        }
        if (_side.IsOverlayOpen)
        {
            if (!_host.IsVisible) SetSlideNow(_host.Width);
            _host.IsVisible = true;
            _slide.X = 0;
            return;
        }
        if (!_host.IsVisible) return;
        var focusInside = FocusInside();
        if (!_side.IsOverlay)
        {
            Hide(focusInside);
            return;
        }
        _slide.X = _host.Width;
        _hideTimer = new DispatcherTimer { Interval = SlideDuration + TimeSpan.FromMilliseconds(20) };
        _hideTimer.Tick += (_, _) =>
        {
            _hideTimer?.Stop();
            if (!_side.IsOverlayOpen && !_side.IsDocked) Hide(focusInside);
        };
        _hideTimer.Start();
    }

    // Hidden, not just moved off screen: a hidden subtree is neither laid out nor composed. Focus
    // that was inside (the pin button that unpinned it) goes back to the chart.
    private void Hide(bool focusWasInside)
    {
        _host.IsVisible = false;
        SetSlideNow(_host.Width is var w && double.IsFinite(w) ? w : 0);
        if (focusWasInside) _chart?.Focus();
    }

    private void SetSlideNow(double x)
    {
        _slide.Transitions = null;
        _slide.X = x;
        _slide.Transitions = _slideTransitions;
    }

    private bool FocusInside() =>
        TopLevel.GetTopLevel(_window)?.FocusManager?.GetFocusedElement() is Visual focused &&
        _host.IsVisualAncestorOf(focused);

    private bool HasSoundSelection()
    {
        var selection = _vm.ChartEditor.Selection;
        return selection.SelectedNote != null || selection.SelectedChord != null ||
               selection.SelectedNotes.Count > 0 || selection.SelectedChords.Count > 0;
    }

    private void OnSelectionChanged(object? sender, EventArgs e)
    {
        var hasSound = HasSoundSelection();
        _side.OnSelectionChanged(hasSound, FocusInside());
        if (hasSound && _side.IsOverlayOpen) Dispatcher.UIThread.Post(KeepSelectionVisible, DispatcherPriority.Loaded);
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Handled || e.Key != Key.Escape || e.KeyModifiers != KeyModifiers.None) return;
        // Only from the editor: Esc in a dialog or popover is theirs.
        if (TopLevel.GetTopLevel(_window)?.FocusManager?.GetFocusedElement() is Visual focused &&
            !_split.IsVisualAncestorOf(focused))
        {
            return;
        }
        if (_side.RequestSlideOut(FocusInside())) e.Handled = true;
    }

    // A click on empty chart space clears the selection, which already slides the panel out; a
    // click that keeps nothing selected (a tool that does not clear) does the same.
    private void OnChartPointerReleased(object? sender, PointerReleasedEventArgs e) =>
        Dispatcher.UIThread.Post(() =>
        {
            if (!HasSoundSelection()) _side.RequestSlideOut(FocusInside());
        });

    private void OnSplitterDragCompleted(object? sender, Avalonia.Input.VectorEventArgs e)
    {
        if (_side.IsDocked) _side.RememberWidth(_split.ColumnDefinitions[2].ActualWidth);
    }

    private void OnSplitSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        if (!_side.IsAtSide) return;
        var fitted = FittedWidth();
        if (_side.IsDocked && Math.Abs(_split.ColumnDefinitions[2].Width.Value - fitted) > 0.5)
            _split.ColumnDefinitions[2].Width = new GridLength(fitted);
        else if (!_side.IsDocked) _host.Width = fitted;
    }

    /// <summary>Pans the chart when the selected note would sit under the overlay.</summary>
    private void KeepSelectionVisible()
    {
        if (_chart is null || !_side.IsOverlayOpen || SelectedTimeMs() is not { } noteMs) return;
        var state = _vm.ProjectState;
        if (state.TimelineFollowsPlayhead && _vm.Transport.IsPlaying) return;
        if (_chart.TranslatePoint(default, _split) is not { } origin) return;
        var panelLeft = _split.Bounds.Width - _host.Width - origin.X;
        if (SideInspectorReveal.AnchorKeepingVisible(noteMs, state.TimelineViewAnchorEffectiveMs, state.PixelsPerMs,
                panelLeft) is not { } anchor)
        {
            return;
        }
        state.TimelineFollowsPlayhead = false;
        state.TimelineViewAnchorMs = TimelineViewMath.ClampAnchorMs(anchor, state.EffectiveTimelineLengthMs);
    }

    private double? SelectedTimeMs()
    {
        var selection = _vm.ChartEditor.Selection;
        var beats = _vm.ChartEditor.Beats;
        if (beats.Count == 0) return null;
        if (selection.SelectedNote is { } note) return note.Position.GetPositionMs(beats);
        if (selection.SelectedChord is { } chord) return chord.Position.GetPositionMs(beats);
        if (selection.SelectedNotes.Count > 0) return selection.SelectedNotes[^1].Position.GetPositionMs(beats);
        return selection.SelectedChords.Count > 0 ? selection.SelectedChords[^1].Position.GetPositionMs(beats) : null;
    }
}
