using System.Globalization;
using Avalonia;
using Avalonia.Media;
using DotCharter.Presentation.Screens.Editor.InspectorV2;
using DotCharter.UI.Controls.Themes;

namespace DotCharter.UI.Controls.InspectorV3;

/// <summary>
///     The board stood on end for the side dock's neck: one column per string, lowest on the left, the fret numbers in
///     the left gutter and the nut on top. The string names, frets and fingers sit in cells above it, so the board draws
///     no names; its gutter and right edge match those cells' first and last grid columns.
/// </summary>
public sealed partial class InspectorV3Board
{
    public static readonly StyledProperty<bool> IsUprightProperty = AvaloniaProperty.Register<InspectorV3Board, bool>(nameof(IsUpright));

    /// <summary>How many frets the upright board shows (7 in layout C, 5 in D).</summary>
    public static readonly StyledProperty<int> UprightFretsProperty = AvaloniaProperty.Register<InspectorV3Board, int>(nameof(UprightFrets), 7);

    /// <summary>The fret-number column's width; the cells above use the same first column.</summary>
    public static readonly StyledProperty<double> UprightGutterProperty =
        AvaloniaProperty.Register<InspectorV3Board, double>(nameof(UprightGutter), 46);

    private const double UprightHead = 26;
    private const double UprightFretHeight = 30;
    private const double OpenY = 9;
    private const double NutY = InspectorV3BoardGeometry.NutY;
    private static readonly IBrush SelectFill = new SolidColorBrush(Color.Parse("#1D2129"));

    public bool IsUpright
    {
        get => GetValue(IsUprightProperty);
        set => SetValue(IsUprightProperty, value);
    }

    public int UprightFrets
    {
        get => GetValue(UprightFretsProperty);
        set => SetValue(UprightFretsProperty, value);
    }

    public double UprightGutter
    {
        get => GetValue(UprightGutterProperty);
        set => SetValue(UprightGutterProperty, value);
    }

    private void RenderUpright(DrawingContext context, InspectorBoardState state)
    {
        var w = Bounds.Width;
        var h = Bounds.Height;
        var n = state.StringCount;
        var frets = UprightFrets;
        var gut = UprightGutter;
        var column = (w - gut - Edge) / n;
        var fh = (h - NutY - Edge) / frets;
        var first = InspectorBoardWindow.First(state, frets, Page);
        double X(int s) => gut + column * (s + 0.5);
        if (state.FocusString >= 0)
            context.DrawRectangle(SelectFill, FocusLine, new Rect(gut + column * state.FocusString + 2, 2, column - 4, h - 4), 5, 5);
        if (state.AnchorFrom is { } anchor)
        {
            var from = Math.Max(anchor, first);
            var to = Math.Min(anchor + state.AnchorWidth - 1, first + frets - 1);
            if (to >= from)
                context.DrawRectangle(AnchorFill, AnchorLine, new Rect(gut, NutY + fh * (from - first), w - gut - 4, fh * (to - from + 1)), 4, 4);
        }
        for (var k = 1; k <= frets; k++)
        {
            context.DrawLine(FretLine, new Point(gut, NutY + fh * k), new Point(w - Edge, NutY + fh * k));
            var label = k == 1 && first > 1 ? first.ToString(CultureInfo.InvariantCulture) + "fr" : (first + k - 1).ToString(CultureInfo.InvariantCulture);
            Text(context, label, gut / 2 + 1, NutY + fh * (k - 0.5), k == 1 && first > 1 ? Ink : Muted, 12, Mono,
                k == 1 && first > 1 ? FontWeight.SemiBold : FontWeight.Normal);
        }
        context.DrawLine(first <= 1 ? new Pen(Ink, 3) : FretLine, new Point(gut, NutY), new Point(w - Edge, NutY));
        for (var s = 0; s < n; s++)
            context.DrawLine(new Pen(ChartTheme.StringBrushFor(s, state.Colors), 2), new Point(X(s), NutY), new Point(X(s), h - Edge));
        var r = Math.Min(Math.Min(column - 8, fh - 6), 22) / 2;
        foreach (var dot in state.Dots.Where(d => d.Fret >= first && d.Fret < first + frets))
            Dot(context, dot, X(dot.StringIndex), NutY + fh * (dot.Fret - first + 0.5), r, ChartTheme.StringBrushFor(dot.StringIndex, state.Colors));
        for (var s = 0; s < n && s < state.Frets.Count; s++)
        {
            if (state.Frets[s] == 0) context.DrawEllipse(null, new Pen(ChartTheme.StringBrushFor(s, state.Colors), 2), new Point(X(s), OpenY), 5, 5);
            else if (state.Frets[s] is null && !state.IsNote) Text(context, "×", X(s), OpenY, Muted, 12, Mono, FontWeight.Normal);
        }
    }
}
