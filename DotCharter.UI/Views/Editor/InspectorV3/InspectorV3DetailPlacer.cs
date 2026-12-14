using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DotCharter.Presentation.Screens.Editor.InspectorV2;
using DotCharter.UI.ViewModels.Editor;

namespace DotCharter.UI.Views.Editor.InspectorV3;

/// <summary>Where a v3 list view's detail stands: in its card beside the list, in the same card under the list, or under its line.</summary>
internal enum InspectorV3DetailHome
{
    UnderLine,
    Beside,
    Below
}

/// <summary>
///     Where a v3 list view's detail stands (<see cref="HomeFor" />): beside the list in its own card on the bottom dock
///     when the area is 500 px or wider (the card is 45 % of it, 272 to 420 px); else in the same card under the list
///     when the area is tall enough for both; else under the current line, in that line's inline host. One detail
///     control moves between the hosts; a list area builds one placer and asks it to place whenever the current line,
///     the list or the dock changes. With the card in use, the list and the card each scroll on their own and the body
///     does not; under the line, the body is the one scroller (<see cref="Lay" />).
/// </summary>
internal sealed class InspectorV3DetailPlacer
{
    private const double BesideFrom = 500;
    private const double BelowFrom = 480;

    private readonly Control _owner;
    private readonly ScrollViewer _area;
    private readonly ScrollViewer _listScroll;
    private readonly ScrollViewer _detailScroll;
    private readonly ItemsControl _rows;
    private readonly string _hostName;
    private readonly Border _card;
    private readonly ContentControl _besideHost;
    private readonly Func<object?> _current;
    private readonly (double Share, double Min)? _cardWidth;
    private Control _detail;
    private InspectorViewModel? _inspector;
    private bool _placing;

    /// <param name="owner">The list view.</param>
    /// <param name="area">The scrolling body whose width decides beside or under.</param>
    /// <param name="listScroll">The list column's own scroller, under what stays above the list.</param>
    /// <param name="detailScroll">The beside card's own scroller.</param>
    /// <param name="rows">The list; each line's template holds a <see cref="ContentControl" /> named <paramref name="hostName" />.</param>
    /// <param name="hostName">The inline host's name.</param>
    /// <param name="card">The beside card.</param>
    /// <param name="besideHost">The beside card's host.</param>
    /// <param name="detail">The detail control.</param>
    /// <param name="current">The current line's item, or null.</param>
    /// <param name="cardWidth">The beside card's share of the body's width and its narrowest width; null keeps 45 % and 272 px.</param>
    public InspectorV3DetailPlacer(Control owner, ScrollViewer area, ScrollViewer listScroll, ScrollViewer detailScroll, ItemsControl rows,
        string hostName, Border card, ContentControl besideHost, Control detail, Func<object?> current, (double Share, double Min)? cardWidth = null)
    {
        _owner = owner;
        _area = area;
        _listScroll = listScroll;
        _detailScroll = detailScroll;
        _rows = rows;
        _hostName = hostName;
        _card = card;
        _besideHost = besideHost;
        _detail = detail;
        _current = current;
        _cardWidth = cardWidth;
        area.SizeChanged += (_, _) => Request();
        // The current line's row can come after the placing (the list was scrolled away, or a fresh pass handed it a new row):
        // place again when it is made, or the detail would stay with no host and no line to show it.
        rows.ContainerPrepared += (_, e) =>
        {
            if (!InCard && ReferenceEquals(e.Container.DataContext, _current())) Request();
        };
    }

    /// <summary>Where the detail stands since the last placing.</summary>
    public InspectorV3DetailHome Home { get; private set; }

    /// <summary>True while the detail stands in its own card beside the list.</summary>
    public bool IsBeside => Home == InspectorV3DetailHome.Beside;

    /// <summary>True while the detail stands in its own card, beside or under the list.</summary>
    public bool InCard => Home != InspectorV3DetailHome.UnderLine;

    /// <summary>The inspector's dock, read from the inspector that hosts the list.</summary>
    public bool IsSideDock => _inspector?.SoundV2.Layouts.Dock == InspectorDock.Side;

    /// <summary>
    ///     The detail control to place. A list with two kinds of line (the Issues area's proposals and findings) swaps it
    ///     with the current line's kind; the one swapped out lets go of its host.
    /// </summary>
    public Control Detail
    {
        get => _detail;
        set
        {
            if (ReferenceEquals(_detail, value)) return;
            Release(_detail, null);
            _detail = value;
        }
    }

    /// <summary>The under-the-line host of a current line that is not one of <c>rows</c>' items; null for theirs.</summary>
    public Func<object, ContentControl?>? InlineHost { get; init; }

    /// <summary>Raised after each placing, for a view that lays out more by the same rule (its head, its strip).</summary>
    public event Action? Placed;

    public void Attach()
    {
        _inspector = _owner.FindAncestorOfType<InspectorView>()?.DataContext as InspectorViewModel;
        _inspector?.SoundV2.Layouts.PropertyChanged += OnLayoutsChanged;
        Request();
    }

    public void Detach()
    {
        _inspector?.SoundV2.Layouts.PropertyChanged -= OnLayoutsChanged;
        _inspector = null;
    }

    private void OnLayoutsChanged(object? sender, PropertyChangedEventArgs e) => Request();

    /// <summary>Places once the list has its lines for the new state (a posted pass, so several changes cost one).</summary>
    public void Request()
    {
        if (_placing) return;
        _placing = true;
        Dispatcher.UIThread.Post(() =>
        {
            _placing = false;
            Place();
        }, DispatcherPriority.Loaded);
    }

    public void Place()
    {
        var current = _current();
        Home = HomeFor(IsSideDock, _area);
        Lay(Home, _area, _listScroll, _detailScroll, _card, _cardWidth);
        _card.IsVisible = InCard && current is not null;
        var inline = InCard || current is null ? null : InlineHost?.Invoke(current) ?? HostOf(current);
        foreach (var host in _rows.GetVisualDescendants().OfType<ContentControl>().Where(c => c.Name == _hostName))
        {
            if (!ReferenceEquals(host, inline) && ReferenceEquals(host.Content, _detail)) host.Content = null;
            host.IsVisible = ReferenceEquals(host, inline);
        }

        if (!InCard && ReferenceEquals(_besideHost.Content, _detail)) _besideHost.Content = null;
        var target = InCard ? _besideHost : inline;
        Release(_detail, target);
        target?.Content = _detail;
        Placed?.Invoke();
    }

    /// <summary>
    ///     Lets go of the detail in whichever host really holds it, found from the detail's own parent, so a row the list
    ///     recycled or detached out of view (not found by walking the list) cannot keep it. Call before giving it a new host.
    /// </summary>
    internal static void Release(Control detail, ContentControl? target)
    {
        var owner = detail.Parent switch
        {
            ContentPresenter { Parent: ContentControl host } => host,
            ContentPresenter { TemplatedParent: ContentControl host } => host,
            ContentControl host => host,
            _ => null
        };
        if (owner is not null && !ReferenceEquals(owner, target) && ReferenceEquals(owner.Content, detail)) owner.Content = null;
    }

    /// <summary>The detail's home for a body of this size: beside on a wide bottom dock, below when tall enough, else under its line.</summary>
    internal static InspectorV3DetailHome HomeFor(bool sideDock, ScrollViewer body) =>
        !sideDock && body.Bounds.Width - 16 >= BesideFrom ? InspectorV3DetailHome.Beside
        : body.Bounds.Height >= BelowFrom ? InspectorV3DetailHome.Below
        : InspectorV3DetailHome.UnderLine;

    /// <summary>
    ///     Puts the card in its place and says who scrolls up and down. With the card in use the body holds still at the
    ///     panel's height, so what sits above the list and the card stay in view while the list and the card each scroll
    ///     on their own; the card takes up to half the height when it stands under the list. Under the line, the body is
    ///     the only scroller. Never two nested scrollers that both scroll up and down: the inner one would catch the wheel
    ///     and the outer one would not move.
    /// </summary>
    internal static void Lay(InspectorV3DetailHome home, ScrollViewer body, ScrollViewer list, ScrollViewer detail, Border card,
        (double Share, double Min)? width = null)
    {
        var (share, min) = width ?? (0.45, 272);
        var inCard = home != InspectorV3DetailHome.UnderLine;
        body.VerticalScrollBarVisibility = inCard ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto;
        list.VerticalScrollBarVisibility = inCard ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
        detail.VerticalScrollBarVisibility = inCard ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
        var below = home == InspectorV3DetailHome.Below;
        Grid.SetColumn(card, below ? 0 : 1);
        Grid.SetRow(card, below ? 1 : 0);
        card.Width = below ? double.NaN : Math.Clamp(Math.Round((body.Bounds.Width - 16) * share), min, 420);
        card.MaxHeight = below ? Math.Round(body.Bounds.Height * 0.5) : double.PositiveInfinity;
        if (card.Parent is not Grid band) return;
        band.ColumnSpacing = below ? 0 : 8;
        band.RowSpacing = 8;
        if (band.RowDefinitions.Count == (below ? 2 : 1)) return;
        band.RowDefinitions = below ? new RowDefinitions("*,Auto") : new RowDefinitions("*");
    }

    private ContentControl? HostOf(object item) =>
        _rows.ContainerFromItem(item)?.GetVisualDescendants().OfType<ContentControl>().FirstOrDefault(c => c.Name == _hostName);
}
