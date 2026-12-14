using System.Globalization;
using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using DotCharter.Presentation.Screens.Editor.InspectorV2;
using DotCharter.UI.Controls.Themes;

namespace DotCharter.UI.Controls.InspectorV3;

/// <summary>
///     The v3 design's lying fretboard: lowest string on top, the string names in the left gutter, open strings as rings
///     and unplayed ones as × beside the nut, the fret numbers underneath, the anchor band while a finding concerns it
///     and a red ring on each dot a finding points at. The frets shown fit the shape and move with
///     <see cref="Page" />; <see cref="ShownCount" /> says how many fit the width. A click picks the string and fret under
///     it (Shift+click places or changes the fret). <see cref="IsUpright" /> stands it on end for the side dock's neck.
/// </summary>
public sealed partial class InspectorV3Board : Control
{
    public static readonly StyledProperty<InspectorBoardState?> StateProperty =
        AvaloniaProperty.Register<InspectorV3Board, InspectorBoardState?>(nameof(State));

    public static readonly StyledProperty<ICommand?> PickCommandProperty =
        AvaloniaProperty.Register<InspectorV3Board, ICommand?>(nameof(PickCommand));

    public static readonly StyledProperty<int> PageProperty = AvaloniaProperty.Register<InspectorV3Board, int>(nameof(Page));

    /// <summary>The whole neck (frets 1–24) instead of the paged close-up.</summary>
    public static readonly StyledProperty<bool> IsFullProperty = AvaloniaProperty.Register<InspectorV3Board, bool>(nameof(IsFull));

    /// <summary>The height a string gets (22, or 32 when the shape table and board stand side by side).</summary>
    public static readonly StyledProperty<double> RowHeightProperty =
        AvaloniaProperty.Register<InspectorV3Board, double>(nameof(RowHeight), 22);

    public static readonly DirectProperty<InspectorV3Board, int> ShownCountProperty =
        AvaloniaProperty.RegisterDirect<InspectorV3Board, int>(nameof(ShownCount), b => b.ShownCount, (b, v) => b.ShownCount = v);

    public const double PerFret = InspectorV3BoardGeometry.PerFret;
    private const double Gutter = InspectorV3BoardGeometry.Gutter;
    private const double OpenX = 31;
    private const double Numbers = InspectorV3BoardGeometry.Numbers;
    private const double Edge = InspectorV3BoardGeometry.Edge;
    private const int FretHandMute = (int)Core.Domain.Guitar.MuteType.Full;
    private const int PalmMute = (int)Core.Domain.Guitar.MuteType.Palm;
    private static readonly IBrush Ground = new SolidColorBrush(Color.Parse("#101216"));
    private static readonly IBrush Muted = new SolidColorBrush(Color.Parse("#A6AFBE"));
    private static readonly IBrush FocusFill = new SolidColorBrush(Color.Parse("#1D2129"));
    private static readonly IPen FocusLine = new Pen(new SolidColorBrush(Color.Parse("#4A72B3")), 1);
    private static readonly IPen FretLine = new Pen(new SolidColorBrush(Color.Parse("#3A4250")), 1);
    private static readonly IBrush Ink = new SolidColorBrush(Color.Parse("#E9EBF1"));
    private static readonly IBrush AnchorFill = new SolidColorBrush(Color.Parse("#FFD596"), 0.09);
    private static readonly IPen AnchorLine = new Pen(new SolidColorBrush(Color.Parse("#EF5350"), 0.55), 1, new DashStyle([3, 3], 0));
    private static readonly IPen BadRing = new Pen(new SolidColorBrush(Color.Parse("#EF5350")), 2);
    private static readonly FontFamily Sans = new("Segoe UI");
    private static readonly FontFamily Mono = new("avares://DotCharter.Tone.UI/Assets/Fonts#JetBrains Mono");
    private int _shownCount = 4;

    static InspectorV3Board()
    {
        AffectsRender<InspectorV3Board>(StateProperty, PageProperty, IsFullProperty, RowHeightProperty, IsUprightProperty, UprightFretsProperty, UprightGutterProperty);
        AffectsMeasure<InspectorV3Board>(StateProperty, RowHeightProperty, IsUprightProperty, UprightFretsProperty);
        FocusableProperty.OverrideDefaultValue<InspectorV3Board>(true);
        CursorProperty.OverrideDefaultValue<InspectorV3Board>(new Cursor(StandardCursorType.Hand));
    }

    public InspectorBoardState? State
    {
        get => GetValue(StateProperty);
        set => SetValue(StateProperty, value);
    }

    public ICommand? PickCommand
    {
        get => GetValue(PickCommandProperty);
        set => SetValue(PickCommandProperty, value);
    }

    public int Page
    {
        get => GetValue(PageProperty);
        set => SetValue(PageProperty, value);
    }

    public bool IsFull
    {
        get => GetValue(IsFullProperty);
        set => SetValue(IsFullProperty, value);
    }

    public double RowHeight
    {
        get => GetValue(RowHeightProperty);
        set => SetValue(RowHeightProperty, value);
    }

    /// <summary>How many frets fit the width (4 to 12).</summary>
    public int ShownCount
    {
        get => _shownCount;
        private set => SetAndRaise(ShownCountProperty, ref _shownCount, value);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsInfinity(availableSize.Width) ? 160 : availableSize.Width;
        if (IsUpright) return new Size(width, UprightHead + UprightFrets * UprightFretHeight);
        return new Size(width, (State?.StringCount ?? 6) * RowHeight + Numbers);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        ShownCount = IsUpright ? UprightFrets : InspectorV3BoardGeometry.Count(finalSize.Width, IsFull);
        return finalSize;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (State is not { StringCount: > 0 } state || PickCommand is not { } command) return;
        var edit = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        var at = e.GetPosition(this);
        var picked = IsUpright
            ? InspectorV3BoardGeometry.PickUpright(state, Bounds.Size, Page, UprightFrets, UprightGutter, at, edit)
            : InspectorV3BoardGeometry.PickAt(state, Bounds.Size, Page, at, edit, IsFull);
        if (picked is not { } pick) return;
        if (command.CanExecute(pick)) command.Execute(pick);
        Focus();
        e.Handled = true;
    }

    public override void Render(DrawingContext context)
    {
        var w = Bounds.Width;
        var h = Bounds.Height;
        context.FillRectangle(Ground, new Rect(Bounds.Size), 6);
        if (State is not { StringCount: > 0 } state) return;
        if (IsUpright)
        {
            RenderUpright(context, state);
            return;
        }
        var n = state.StringCount;
        var count = InspectorV3BoardGeometry.Count(w, IsFull);
        var first = IsFull ? 1 : InspectorBoardWindow.First(state, count, Page);
        var fw = (w - Gutter - Edge) / count;
        var rh = (h - Numbers) / n;
        double Y(int s) => rh * s + rh / 2;
        if (state.FocusString >= 0)
            context.DrawRectangle(FocusFill, FocusLine, new Rect(2, rh * state.FocusString + 1, w - 4, rh - 2), 4, 4);
        for (var i = 1; i <= count; i++)
            context.DrawLine(FretLine, new Point(Gutter + fw * i, rh / 2), new Point(Gutter + fw * i, h - Numbers - rh / 2));
        context.DrawLine(new Pen(Ink, first <= 1 ? 3 : 1), new Point(Gutter - 1, rh / 2 - 1), new Point(Gutter - 1, h - Numbers - rh / 2 + 1));
        for (var s = 0; s < n; s++)
        {
            var colour = ChartTheme.StringBrushFor(s, state.Colors);
            context.DrawLine(new Pen(colour, 2), new Point(Gutter, Y(s)), new Point(w - Edge, Y(s)));
            Text(context, state.Labels[s], 12, Y(s), Ink, rh < 15 ? 10 : 12, Sans, FontWeight.Bold);
        }
        if (state.AnchorFrom is { } anchor)
        {
            var from = Math.Max(anchor, first);
            var to = Math.Min(anchor + state.AnchorWidth - 1, first + count - 1);
            if (to >= from)
                context.DrawRectangle(AnchorFill, AnchorLine, new Rect(Gutter + fw * (from - first), 2, fw * (to - from + 1), h - Numbers - 2), 4, 4);
        }
        var r = Math.Min(Math.Min(rh - (state.IsNote ? 1 : 4), 20), fw - 4) / 2;
        foreach (var dot in state.Dots.Where(d => d.Fret >= first && d.Fret < first + count))
            Dot(context, dot, Gutter + fw * (dot.Fret - first + 0.5), Y(dot.StringIndex), r, ChartTheme.StringBrushFor(dot.StringIndex, state.Colors));
        for (var s = 0; s < n && s < state.Frets.Count; s++)
        {
            if (state.Frets[s] == 0) context.DrawEllipse(null, new Pen(ChartTheme.StringBrushFor(s, state.Colors), 2), new Point(OpenX, Y(s)), 5, 5);
            else if (state.Frets[s] is null && !state.IsNote) Text(context, "×", OpenX, Y(s), Muted, 12, Mono, FontWeight.Normal);
        }
        for (var i = 0; i < count; i++)
            Text(context, (first + i).ToString(CultureInfo.InvariantCulture), Gutter + fw * (i + 0.5), h - 10, Muted, 12, Mono, FontWeight.Normal);
    }

    private static void Dot(DrawingContext context, InspectorBoardDot dot, double x, double y, double r, IBrush colour)
    {
        using (context.PushOpacity(dot.IsGhost ? 0.4 : 1))
        {
            if (dot.Mute == FretHandMute)
            {
                var k = r * 0.75;
                var pen = new Pen(colour, 3, lineCap: PenLineCap.Round);
                context.DrawLine(pen, new Point(x - k, y - k), new Point(x + k, y + k));
                context.DrawLine(pen, new Point(x + k, y - k), new Point(x - k, y + k));
                return;
            }
            context.DrawEllipse(colour, null, new Point(x, y), r, r);
        }
        if (dot.Mute == PalmMute) context.DrawEllipse(null, new Pen(colour, 1.5, new DashStyle([3, 2], 0)), new Point(x, y), r + 3, r + 3);
        if (dot.IsFinding) context.DrawEllipse(null, BadRing, new Point(x, y), r + (dot.Mute == PalmMute ? 5.5 : 2.5), r + (dot.Mute == PalmMute ? 5.5 : 2.5));
        if (dot.Finger.Length > 0 && r >= 6.5) Text(context, dot.Finger, x, y, Ground, r < 8 ? 10 : 12, Sans, FontWeight.Bold);
    }

    private static void Text(DrawingContext context, string text, double cx, double cy, IBrush brush, double size, FontFamily family, FontWeight weight)
    {
        var formatted = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(family, FontStyle.Normal, weight), size, brush);
        context.DrawText(formatted, new Point(cx - formatted.Width / 2, cy - formatted.Height / 2));
    }
}
