using Avalonia;
using Avalonia.Controls;

namespace DotCharter.UI.Controls.InspectorV3;

/// <summary>
///     The v3 head's lines. Its seven children in order are the kind ("Chord"), the name, the sound summary, the
///     findings pill, the ‹ n / m › stepper, the strings filter and the queue picker.
///     <para>
///         Bottom dock: on one line they read kind, name, summary, pill, filter, picker, stepper, the summary taking
///         what is left. When that would leave the summary less than it needs (up to 200 px), the head takes two lines:
///         kind, name, summary, pill and stepper; then the filter left and the picker right. A short summary (a note's
///         "0:14.80") so keeps the picker on the first line, and the second line is there only for what has no room.
///     </para>
///     <para>
///         Side dock (<see cref="IsSide" />): the summary always has its own line under the name. The first line is
///         kind and name on the left and pill, filter, picker and stepper on the right; when they do not fit, filter
///         and picker go to a third line.
///     </para>
///     Hidden children take no room.
/// </summary>
public sealed class InspectorV3HeadPanel : Panel
{
    public static readonly StyledProperty<bool> IsSideProperty = AvaloniaProperty.Register<InspectorV3HeadPanel, bool>(nameof(IsSide));

    public const double Gap = 8;
    public const double Row = 28;
    private const double SideRowGap = 2;
    private const double SubLine = 16;
    private const double SummaryRoom = 200;
    private const int Kind = 0, Ident = 1, Sub = 2, Pill = 3, Stepper = 4, Scope = 5, Move = 6;

    static InspectorV3HeadPanel() => AffectsMeasure<InspectorV3HeadPanel>(IsSideProperty);

    public bool IsSide
    {
        get => GetValue(IsSideProperty);
        set => SetValue(IsSideProperty, value);
    }

    /// <summary>True while the filter and the picker have a line of their own.</summary>
    public bool IsTwoLines { get; private set; }

    protected override Size MeasureOverride(Size availableSize)
    {
        foreach (var child in Children) child.Measure(Size.Infinity);
        if (Children.Count != 7) return default;
        var width = double.IsInfinity(availableSize.Width) ? Needed() : availableSize.Width;
        IsTwoLines = Needed() > width;
        if (IsSide)
        {
            Children[Sub].Measure(new Size(width, SubLine));
            var lines = Row + (Shown(Sub) ? SideRowGap + SubLine : 0) + (IsTwoLines && Shown(Scope, Move) ? SideRowGap * 2 + Row : 0);
            return new Size(width, lines);
        }
        var room = width - Fixed(IsTwoLines ? [Kind, Ident, Pill, Stepper] : [Kind, Ident, Pill, Scope, Move, Stepper]);
        Children[Sub].Measure(new Size(Math.Max(0, room), Row));
        return new Size(width, IsTwoLines && Shown(Scope, Move) ? Row * 2 + Gap * 2 : Row);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (Children.Count != 7) return finalSize;
        if (IsSide)
        {
            ArrangeSide(finalSize);
            return finalSize;
        }
        var top = IsTwoLines ? [Kind, Ident, Sub, Pill, Stepper] : new[] { Kind, Ident, Sub, Pill, Scope, Move, Stepper };
        var room = finalSize.Width - Fixed(top.Where(i => i != Sub));
        var x = 0.0;
        foreach (var i in top.Where(i => Children[i].IsVisible))
        {
            var w = i == Sub ? Math.Max(0, room) : Children[i].DesiredSize.Width;
            Place(i, x, 0, w);
            x += w + Gap;
        }
        if (IsTwoLines) PlaceScopeLine(finalSize.Width, Row + Gap * 2);
        return finalSize;
    }

    private void ArrangeSide(Size finalSize)
    {
        var x = 0.0;
        foreach (var i in new[] { Kind, Ident }.Where(i => Children[i].IsVisible))
        {
            Place(i, x, 0, Children[i].DesiredSize.Width);
            x += Children[i].DesiredSize.Width + Gap;
        }
        var right = finalSize.Width;
        var end = IsTwoLines ? new[] { Stepper, Pill } : [Stepper, Move, Scope, Pill];
        foreach (var i in end.Where(i => Children[i].IsVisible))
        {
            right -= Children[i].DesiredSize.Width;
            Place(i, right, 0, Children[i].DesiredSize.Width);
            right -= Gap;
        }
        var y = Row + SideRowGap;
        if (Children[Sub].IsVisible)
        {
            Children[Sub].Arrange(new Rect(0, y, finalSize.Width, SubLine));
            y += SubLine;
        }
        if (IsTwoLines) PlaceScopeLine(finalSize.Width, y + SideRowGap * 2);
    }

    private void PlaceScopeLine(double width, double y)
    {
        if (Children[Scope].IsVisible) Place(Scope, 0, y, Children[Scope].DesiredSize.Width);
        if (Children[Move].IsVisible) Place(Move, width - Children[Move].DesiredSize.Width, y, Children[Move].DesiredSize.Width);
    }

    private void Place(int i, double x, double y, double width)
    {
        var child = Children[i];
        var h = Math.Min(Row, child.DesiredSize.Height);
        child.Arrange(new Rect(x, y + (Row - h) / 2, width, h));
    }

    private bool Shown(params int[] indices) => indices.Any(i => Children[i].IsVisible);

    /// <summary>What the fixed children of <paramref name="indices" /> take, with the gaps after each.</summary>
    private double Fixed(IEnumerable<int> indices)
    {
        var shown = indices.Where(i => Children[i].IsVisible).ToList();
        return shown.Sum(i => Children[i].DesiredSize.Width) + Gap * shown.Count;
    }

    /// <summary>The single line's width: the bottom dock keeps room for the summary (all of a short one, 200 px of a long
    ///     one), the side dock none (it has its own line).</summary>
    private double Needed() => Fixed([Kind, Ident, Pill, Scope, Move, Stepper]) + (IsSide ? 0 : SummaryNeed());

    private double SummaryNeed() => Children[Sub].IsVisible ? Math.Min(SummaryRoom, Children[Sub].DesiredSize.Width) : 0;
}
