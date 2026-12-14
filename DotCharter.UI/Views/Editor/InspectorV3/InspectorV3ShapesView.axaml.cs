using System.ComponentModel;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DotCharter.Presentation.Contracts.Editor;
using DotCharter.Presentation.Navigation;
using DotCharter.Presentation.Screens.Editor.InspectorV2;
using DotCharter.Tone.UI.Controls;
using DotCharter.UI.ViewModels.Editor;
using DotCharter.UI.Views.Shell;

namespace DotCharter.UI.Views.Editor.InspectorV3;

/// <summary>
///     The v3 Chord area (the design's list view) on the shapes screen. One detail view shows the current shape: in its
///     own card beside the list on the bottom dock from 500 px, under the list when there is height for both, else under
///     the current line (<see cref="Place" />).
/// </summary>
public partial class InspectorV3ShapesView : UserControl
{
    /// <summary>The list line's frets without the spaces ("x02210"), as the design prints them; two-digit frets keep theirs.</summary>
    public static readonly IValueConverter CompactFrets = new FuncValueConverter<string?, string>(text =>
        text is null ? "" : text.Split(' ', StringSplitOptions.RemoveEmptyEntries) is var parts && parts.All(p => p.Length == 1) ? string.Concat(parts) : text);

    private readonly InspectorV3ShapeDetailView _detail = new();
    private readonly EffectiveVisibilityWatcher _visibility;
    private readonly ScreenViewPresence _presence = new();
    private IShapePanelScreen? _screen;
    private InspectorViewModel? _inspector;
    private bool _placing;
    private int _all;
    private int _attention;

    public InspectorV3ShapesView()
    {
        _visibility = new EffectiveVisibilityWatcher(this, _ => ReportVisibility());
        InitializeComponent();
        V3ShapesScroll.SizeChanged += (_, _) => RequestPlace();
    }

    /// <summary>Where the detail stands since the last placing (<see cref="InspectorV3DetailPlacer.HomeFor" />).</summary>
    internal InspectorV3DetailHome Home { get; private set; }

    /// <summary>True while the detail stands in its own card beside the list.</summary>
    public bool IsBeside => Home == InspectorV3DetailHome.Beside;

    internal InspectorV3ShapeDetailView Detail => _detail;

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Follow(DataContext as IShapePanelScreen);
        _inspector = this.FindAncestorOfType<InspectorView>()?.DataContext as InspectorViewModel;
        _inspector?.SoundV2.Layouts.PropertyChanged += OnLayoutsChanged;
        RequestPlace();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        Follow(null);
        _inspector?.SoundV2.Layouts.PropertyChanged -= OnLayoutsChanged;
        _inspector = null;
        base.OnDetachedFromVisualTree(e);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (TopLevel.GetTopLevel(this) is not null) Follow(DataContext as IShapePanelScreen);
        ReportVisibility();
        RequestPlace();
    }

    private void Follow(IShapePanelScreen? screen)
    {
        if (ReferenceEquals(screen, _screen)) return;
        _screen?.PropertyChanged -= OnScreenChanged;
        _screen = screen;
        _screen?.PropertyChanged += OnScreenChanged;
        ShowCounts();
    }

    private void OnScreenChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(IShapePanelScreen.CurrentRow) or nameof(IShapePanelScreen.Rows)) RequestPlace();
        if (e.PropertyName is nameof(IShapePanelScreen.Rows) or nameof(IShapePanelScreen.ShowAttentionOnly)) ShowCounts();
    }

    /// <summary>
    ///     The tabs' counts: every shape and the shapes with a problem, read off the list while no search narrows it (the
    ///     attention filter's list is exactly the problem shapes).
    /// </summary>
    private void ShowCounts()
    {
        if (_screen is null) return;
        if (string.IsNullOrEmpty(_screen.SearchText))
        {
            if (!_screen.ShowAttentionOnly) _all = _screen.Rows.Count;
            _attention = _screen.ShowAttentionOnly ? _screen.Rows.Count : _screen.Rows.Count(r => r.HasIssue);
        }

        V3ShapesAll.Content = string.Format(CultureInfo.CurrentCulture, V3ShapesAllFormat.Text ?? "{0}", _all);
        V3ShapesAttention.Content = string.Format(CultureInfo.CurrentCulture, V3ShapesAttentionFormat.Text ?? "{0}", _attention);
    }

    private void OnLayoutsChanged(object? sender, PropertyChangedEventArgs e) => RequestPlace();

    private void ReportVisibility() => _presence.Report(DataContext as IScreenLifecycle, _visibility.IsEffectivelyVisible);

    private void OnAllTab(object? sender, RoutedEventArgs e) => _screen?.ShowAttentionOnly = false;

    private void OnAttentionTab(object? sender, RoutedEventArgs e) => _screen?.ShowAttentionOnly = true;

    private void OnRowClick(object? sender, RoutedEventArgs e)
    {
        if (_screen is not null && sender is Control { DataContext: IShapePanelRow row }) _screen.CurrentRow = row;
    }

    /// <summary>Once the list has its lines for the new state, puts the detail where the design does.</summary>
    private void RequestPlace()
    {
        if (_placing) return;
        _placing = true;
        Dispatcher.UIThread.Post(() =>
        {
            _placing = false;
            Place();
        }, DispatcherPriority.Loaded);
    }

    /// <summary>
    ///     Beside on the bottom dock when the area is 500 px or wider, else in the same card under the list when the area
    ///     is tall enough, else under the current line (<see cref="InspectorV3DetailPlacer.HomeFor" />). The head's tabs sit
    ///     at the right on the bottom dock and after the title on the side.
    /// </summary>
    internal void Place()
    {
        var side = _inspector?.SoundV2.Layouts.Dock == InspectorDock.Side;
        Home = InspectorV3DetailPlacer.HomeFor(side, V3ShapesScroll);
        InspectorV3DetailPlacer.Lay(Home, V3ShapesScroll, V3ShapesListScroll, V3ShapesDetailScroll, V3ShapesDetailCard);
        var inCard = Home != InspectorV3DetailHome.UnderLine;
        Grid.SetColumn(V3ShapesTabs, side ? 1 : 2);
        V3ShapesDetailCard.IsVisible = IsBeside || (inCard && _screen?.CurrentRow is not null);
        V3ShapesDetailCard.Padding = new Thickness(10, 8);
        _detail.DataContext = _screen?.CurrentRow;
        _detail.Labels = _inspector?.StringLabels ?? [];
        _detail.V3ShapeBoard.RowHeight = IsBeside ? 34 : 18;
        var inline = inCard || _screen?.CurrentRow is not { } current ? null : HostOf(current);
        foreach (var host in V3ShapesRows.GetVisualDescendants().OfType<ContentControl>().Where(c => c.Name == "V3ShapeInlineHost"))
        {
            if (!ReferenceEquals(host, inline) && ReferenceEquals(host.Content, _detail)) host.Content = null;
            host.IsVisible = ReferenceEquals(host, inline);
        }

        if (!inCard && ReferenceEquals(V3ShapesBesideHost.Content, _detail)) V3ShapesBesideHost.Content = null;
        InspectorV3DetailPlacer.Release(_detail, inCard ? V3ShapesBesideHost : inline);
        if (inCard) V3ShapesBesideHost.Content = _detail;
        else inline?.Content = _detail;
    }

    private ContentControl? HostOf(IShapePanelRow row) =>
        V3ShapesRows.ContainerFromItem(row)?.GetVisualDescendants().OfType<ContentControl>().FirstOrDefault(c => c.Name == "V3ShapeInlineHost");
}
