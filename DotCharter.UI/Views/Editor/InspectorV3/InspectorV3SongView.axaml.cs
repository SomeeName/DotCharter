using System.ComponentModel;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using DotCharter.UI.ViewModels.Editor;

namespace DotCharter.UI.Views.Editor.InspectorV3;

/// <summary>The Song area's colours: a name's block fill, block text and list swatch, by the name's place in song order.</summary>
public static class InspectorV3SongPalette
{
    /// <summary>How many colours there are before they repeat (InspectorV3Sections.axaml's <c>V3Song{n}*</c> brushes).</summary>
    public const int Count = 8;

    public static readonly IValueConverter Fill = Brush("Fill");
    public static readonly IValueConverter Text = Brush("Text");
    public static readonly IValueConverter Mark = Brush("Mark");

    /// <summary>Sections and tone changes carry their name's swatch; phrases do not.</summary>
    public static readonly IValueConverter HasSwatch = new FuncValueConverter<SongPlaceKind, bool>(kind => kind != SongPlaceKind.Phrase);

    /// <summary>Sections and phrases show how long they last; a tone change shows its tag instead.</summary>
    public static readonly IValueConverter HasLength = new FuncValueConverter<SongPlaceKind, bool>(kind => kind != SongPlaceKind.Tone);

    /// <summary>A tone change's name is bold, as the design prints it.</summary>
    public static readonly IValueConverter NameWeight =
        new FuncValueConverter<SongPlaceKind, FontWeight>(kind => kind == SongPlaceKind.Tone ? FontWeight.SemiBold : FontWeight.Normal);

    /// <summary>A box holding text it cannot read gets the red line; otherwise the usual one.</summary>
    public static readonly IValueConverter ErrorLine = new FuncValueConverter<bool, IBrush?>(bad =>
        Application.Current?.TryFindResource(bad ? "V3Bad" : "V3Line", out var brush) == true ? brush as IBrush : null);

    private static FuncValueConverter<int, IBrush?> Brush(string part) => new(index =>
        Application.Current?.TryFindResource(string.Create(CultureInfo.InvariantCulture, $"V3Song{index % Count}{part}"), out var brush) == true
            ? brush as IBrush
            : null);
}

/// <summary>
///     The v3 Song area (the design's list view) on the Song tab's places. One detail view shows the current line: in
///     its own card beside the list on the bottom dock from 500 px, else under the current line (<see cref="InspectorV3DetailPlacer" />).
/// </summary>
public partial class InspectorV3SongView : UserControl
{
    public static readonly StyledProperty<double> BlockWidthProperty =
        AvaloniaProperty.Register<InspectorV3SongView, double>(nameof(BlockWidth), 60);

    private const double BesideFrom = 500;
    private const double BlockGap = 2;
    private const double StripBarRoom = 14;

    private readonly InspectorV3SongDetailView _detail = new();
    private readonly InspectorV3DetailPlacer _placer;
    private SongPlacesViewModel? _places;
    private bool _showPending = true;
    private (SongPlaceKind Kind, string Name, int Ordinal)? _shownPlace;
    private IDisposable? _stripLog;

    public InspectorV3SongView()
    {
        InitializeComponent();
        _placer = new InspectorV3DetailPlacer(this, V3SongScroll, V3SongListScroll, V3SongDetailScroll,
            V3SongRows, "V3SongInlineHost", V3SongDetailCard, V3SongBesideHost, _detail,
            () => _places?.Current);
        _placer.Placed += OnPlaced;
        V3SongHead.SizeChanged += (_, _) => PlaceHead();
        V3SongStrip.ScrollChanged += (_, _) => MakeRoomForStripBar();
    }

    /// <summary>The strip has more blocks than it shows: its scrollbar is in view.</summary>
    public bool StripOverflows => V3SongStrip.Extent.Width > V3SongStrip.Viewport.Width + 0.5;

    /// <summary>The strip's scrollbar lies over the strip's foot, so while it shows the blocks leave room for it under their times.</summary>
    private void MakeRoomForStripBar()
    {
        var room = new Thickness(0, 0, 0, StripOverflows ? StripBarRoom : 0);
        if (V3SongBlocks.Margin != room) V3SongBlocks.Margin = room;
    }

    /// <summary>One timeline block's width: the strip's width shared by eight blocks (four under 500 px).</summary>
    public double BlockWidth
    {
        get => GetValue(BlockWidthProperty);
        set => SetValue(BlockWidthProperty, value);
    }

    /// <summary>True while the detail stands in its own card beside the list.</summary>
    public bool IsBeside => _placer.IsBeside;

    internal InspectorV3SongDetailView Detail => _detail;

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Follow(DataContext as SongPlacesViewModel);
        _placer.Attach();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        Follow(null);
        _placer.Detach();
        base.OnDetachedFromVisualTree(e);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (TopLevel.GetTopLevel(this) is not null) Follow(DataContext as SongPlacesViewModel);
        _placer.Request();
    }

    private void Follow(SongPlacesViewModel? places)
    {
        if (ReferenceEquals(places, _places)) return;
        _places?.PropertyChanged -= OnPlacesChanged;
        _stripLog?.Dispose();
        _stripLog = places is null ? null : StripScrollBackLog.ToSink("Song strip").Watch(V3SongStrip);
        _places = places;
        _showPending = true;
        _shownPlace = null;
        _places?.PropertyChanged += OnPlacesChanged;
        _detail.DataContext = places;
    }

    private void OnPlacesChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(SongPlacesViewModel.Current)) _showPending = true;
        if (e.PropertyName is nameof(SongPlacesViewModel.Current) or nameof(SongPlacesViewModel.Tab) or nameof(SongPlacesViewModel.HasRows))
            _placer.Request();
    }

    private void OnTab(object? sender, RoutedEventArgs e)
    {
        if (_places is not null && sender is Button { Tag: string tag } && int.TryParse(tag, NumberStyles.Integer, CultureInfo.InvariantCulture, out var tab))
            _places.Tab = tab;
    }

    private void OnBlockPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is Control { DataContext: SongPlaceRow row }) _places?.Current = row;
    }

    /// <summary>A double-click on a block moves the playhead to that block's place (the first click already made it the current line).</summary>
    private void OnBlockDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (sender is Control { DataContext: SongPlaceRow row }) _places?.JumpCommand.Execute(row);
    }

    /// <summary>After each placing, lays out the timeline strip by the same rule: eight blocks a row from 500 px, four below.</summary>
    private void OnPlaced()
    {
        var strip = V3SongStrip.Bounds.Width;
        if (strip > 0)
        {
            var columns = V3SongScroll.Bounds.Width - 16 >= BesideFrom ? 8 : 4;
            BlockWidth = Math.Max(24, Math.Floor((strip - (columns - 1) * BlockGap) / columns));
        }

        ShowCurrentBlock();
        PlaceHead();
    }

    private static (SongPlaceKind, string, int)? PlaceOf(SongPlaceRow? row) => row is null ? null : (row.Kind, row.Name, row.Ordinal);

    /// <summary>
    ///     Scrolls the strip so the current line's block is in view (only the strip: the body stays where it is). Runs once
    ///     per move to another place: every placing calls it, and a placing also follows each size change, so doing it every
    ///     time put the strip back whenever the user scrolled it away from the selected block. A fresh read of the lists
    ///     (an undo step, the phrase list rebuilt) makes an equal line current again; that is not a move, so the strip stays.
    /// </summary>
    internal void ShowCurrentBlock()
    {
        if (!_showPending) return;
        if (_places?.Current is not { } current) return;
        var index = _places.Rows.IndexOf(current);
        if (index < 0) return;
        var left = index * (BlockWidth + BlockGap);
        var right = left + BlockWidth;
        var offset = V3SongStrip.Offset.X;
        var view = V3SongStrip.Viewport.Width;
        if (view <= 0) return;
        _showPending = false;
        // Reading the lists again hands over an equal line for the same place (often through a moment with no line at all):
        // only a move to another place scrolls the strip, or it jumps back while the user scrolls it.
        var place = PlaceOf(current);
        if (place == _shownPlace) return;
        _shownPlace = place;
        if (left < offset) V3SongStrip.Offset = new Vector(left, 0);
        else if (right > offset + view) V3SongStrip.Offset = new Vector(right - view, 0);
    }

    /// <summary>The head keeps the title, tabs and add verb on one line while they fit; else the tabs take a second line.</summary>
    private void PlaceHead()
    {
        var width = V3SongHead.Bounds.Width - 20;
        if (width <= 0) return;
        // The side dock packs the title, tabs and verb from the left; the bottom dock puts the tabs and verb at the right.
        V3SongHeadGrid.ColumnDefinitions[0].Width = _placer.IsSideDock ? GridLength.Auto : GridLength.Star;
        V3SongTabs.Measure(Size.Infinity);
        V3SongAdd.Measure(Size.Infinity);
        var title = 60;
        var two = title + V3SongTabs.DesiredSize.Width + V3SongAdd.DesiredSize.Width + 16 > width;
        Grid.SetRow(V3SongTabs, two ? 1 : 0);
        Grid.SetColumn(V3SongTabs, two ? 0 : 1);
        Grid.SetColumnSpan(V3SongTabs, two ? 3 : 1);
    }
}
