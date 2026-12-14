// WindowChromeView: the window chrome's three rows (title bar, back bar, window
// caption) - their move-drag strips, double-click maximize, caption buttons and
// the maximize glyph that swaps to a restore glyph while maximized, and where the
// title bar's places sit.

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using DotCharter.Presentation.Shared;

namespace DotCharter.UI.Views.Shell;

public partial class WindowChromeView : UserControl
{
    private const string MaximizeGlyphPath = "M 1,1 H 9 V 9 H 1 Z M 2,2 V 8 H 8 V 2 Z";
    private const string RestoreGlyphPath = "M 3,0 H 10 V 7 H 8 V 2 H 3 Z M 0,3 H 7 V 10 H 0 Z M 1,4 V 9 H 6 V 4 Z";

    private double _paletteTextWidth;

    public WindowChromeView()
    {
        InitializeComponent();
        TitleBarRow.SizeChanged += (_, _) => PlaceTitleBarPlaces();
        MainMenuBarHost.SizeChanged += (_, _) => PlaceTitleBarPlaces();
        TitleBarContext.SizeChanged += (_, _) => PlaceTitleBarPlaces();
        TitleBarPlaces.SizeChanged += (_, _) => PlaceTitleBarPlaces();
    }

    /// <summary>
    ///     Puts the places centred in the whole title bar when they clear the menu and the
    ///     right-hand cluster, else right after the menu, else icons only, and last takes the
    ///     words off "Go to anything" too. The places sit in the drag strip's column, so
    ///     centring is a left margin inside that column.
    /// </summary>
    internal void PlaceTitleBarPlaces()
    {
        var places = TitleBarPlaces;
        places.NotePillWidth();
        if (TitleGoToAnythingText.IsVisible) _paletteTextWidth = TitleGoToAnythingText.Bounds.Width;

        // Where the cluster would start with its words, so a short "Go to anything" can grow back.
        var clusterLeft = TitleBarContext.Bounds.Left - (TitleGoToAnythingText.IsVisible ? 0 : _paletteTextWidth);
        var menuRight = MainMenuBarHost.Bounds.Right;
        var mode = TitleBarPlacesLayout.Decide(TitleBarRow.Bounds.Width, menuRight, clusterLeft,
            places.LabelledWidth, places.IconsWidth, places.DividerWidth);
        if (mode != places.Mode) places.Apply(mode);
        TitleGoToAnythingText.IsVisible = mode != TitleBarPlacesMode.IconsAndShortSearch;

        var dragLeft = TitleBarDragArea.Bounds.Left;
        var left = mode == TitleBarPlacesMode.Centred
            ? (TitleBarRow.Bounds.Width - places.LabelledWidth) / 2 - dragLeft
            : menuRight + TitleBarPlacesLayout.Gap / 2 - dragLeft;
        var margin = new Thickness(Math.Max(0, left), 0, 0, 0);
        if (places.Margin != margin) places.Margin = margin;
    }

    /// <summary>The three rows' move-drag strips: the title bar's, the back bar's and
    /// the window caption's. With <c>WindowDecorations="BorderOnly"</c> they are the
    /// only way to move the window.</summary>
    internal IReadOnlyList<Border> DragAreas => [TitleBarDragArea, BackBarDragArea, WindowCaptionDragArea];

    /// <summary>The three maximize buttons' glyphs, in the same row order.</summary>
    internal IReadOnlyList<PathIcon> MaximizeGlyphs => [MaximizeGlyph, BackBarMaximizeGlyph, CaptionMaximizeGlyph];

    /// <summary>
    ///     Standard desktop convention: the maximize button shows a restore glyph
    ///     while the window is maximized. <c>MainWindow.OnPropertyChanged</c> calls
    ///     this on every <c>WindowState</c> change.
    /// </summary>
    internal void ShowWindowState(WindowState state)
    {
        foreach (var glyph in MaximizeGlyphs)
            glyph.Data = Geometry.Parse(state == WindowState.Maximized ? RestoreGlyphPath : MaximizeGlyphPath);
    }

    private Window? HostWindow => TopLevel.GetTopLevel(this) as Window;

    private void TitleBar_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (HostWindow is { } window && e.GetCurrentPoint(window).Properties.IsLeftButtonPressed)
            window.BeginMoveDrag(e);
    }

    private void TitleBar_DoubleTapped(object? sender, TappedEventArgs e) => ToggleMaximized();

    private void MinimizeWindow(object? sender, RoutedEventArgs e)
    {
        if (HostWindow is { } window) window.WindowState = WindowState.Minimized;
    }

    private void MaximizeWindow(object? sender, RoutedEventArgs e) => ToggleMaximized();

    private void CloseWindow(object? sender, RoutedEventArgs e) => HostWindow?.Close();

    private void ToggleMaximized()
    {
        if (HostWindow is { } window)
            window.WindowState = window.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    }
}
