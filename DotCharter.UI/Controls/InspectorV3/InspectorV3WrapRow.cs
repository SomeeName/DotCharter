using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;

namespace DotCharter.UI.Controls.InspectorV3;

/// <summary>
///     A wrapping row like the design's flex rows: children left to right, onto the next line when they do not fit, and a
///     child marked <see cref="PushesRightProperty" /> takes the line's spare room before it (CSS <c>margin-left: auto</c>),
///     so the chips after the fields stand at the right edge until they wrap. A child marked <see cref="GrowsProperty" />
///     never gets less than its own width and shares the line's spare room up to its MaxWidth (CSS <c>flex: 1 1 0</c> with
///     <c>min-width: max-content</c>), as the design's option rows do.
/// </summary>
public sealed class InspectorV3WrapRow : Panel
{
    public static readonly AttachedProperty<bool> PushesRightProperty =
        AvaloniaProperty.RegisterAttached<InspectorV3WrapRow, Control, bool>("PushesRight");

    public static readonly AttachedProperty<bool> GrowsProperty = AvaloniaProperty.RegisterAttached<InspectorV3WrapRow, Control, bool>("Grows");

    public static readonly StyledProperty<double> ItemSpacingProperty = AvaloniaProperty.Register<InspectorV3WrapRow, double>(nameof(ItemSpacing), 8);

    public static readonly StyledProperty<double> LineSpacingProperty = AvaloniaProperty.Register<InspectorV3WrapRow, double>(nameof(LineSpacing), 4);

    static InspectorV3WrapRow() => AffectsMeasure<InspectorV3WrapRow>(ItemSpacingProperty, LineSpacingProperty);

    public double ItemSpacing
    {
        get => GetValue(ItemSpacingProperty);
        set => SetValue(ItemSpacingProperty, value);
    }

    public double LineSpacing
    {
        get => GetValue(LineSpacingProperty);
        set => SetValue(LineSpacingProperty, value);
    }

    public static bool GetPushesRight(Control control) => control.GetValue(PushesRightProperty);

    public static void SetPushesRight(Control control, bool value) => control.SetValue(PushesRightProperty, value);

    public static bool GetGrows(Control control) => control.GetValue(GrowsProperty);

    public static void SetGrows(Control control, bool value) => control.SetValue(GrowsProperty, value);

    /// <summary>How many lines the last layout took.</summary>
    public int LineCount { get; private set; }

    protected override Size MeasureOverride(Size availableSize)
    {
        foreach (var child in Children) child.Measure(new Size(availableSize.Width, double.PositiveInfinity));
        var lines = Lines(availableSize.Width);
        var width = lines.Count == 0 ? 0 : lines.Max(l => l.Width);
        var height = lines.Sum(l => l.Height) + LineSpacing * Math.Max(0, lines.Count - 1);
        return new Size(double.IsInfinity(availableSize.Width) ? width : Math.Min(width, availableSize.Width), height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var lines = Lines(finalSize.Width);
        LineCount = lines.Count;
        var y = 0.0;
        foreach (var line in lines)
        {
            var widths = Grown(line, Math.Max(0, finalSize.Width - line.Width));
            var spare = Math.Max(0, finalSize.Width - line.Width - widths.Sum() + line.Children.Sum(c => c.DesiredSize.Width));
            var x = 0.0;
            for (var i = 0; i < line.Children.Count; i++)
            {
                var child = line.Children[i];
                if (GetPushesRight(child) && i > 0) x += spare;
                var top = child.VerticalAlignment == VerticalAlignment.Top ? y : y + (line.Height - child.DesiredSize.Height) / 2;
                child.Arrange(new Rect(x, top, widths[i], child.DesiredSize.Height));
                x += widths[i] + ItemSpacing;
            }
            y += line.Height + LineSpacing;
        }
        return finalSize;
    }

    /// <summary>Each child's width on its line: its own, plus an even share of the spare room for a growing child, up to its MaxWidth.</summary>
    private static double[] Grown(Line line, double spare)
    {
        var widths = line.Children.Select(c => c.DesiredSize.Width).ToArray();
        var growing = Enumerable.Range(0, widths.Length).Where(i => GetGrows(line.Children[i])).ToList();
        while (spare > 0.5 && growing.Count > 0)
        {
            var share = spare / growing.Count;
            foreach (var i in growing.ToList())
            {
                var room = Math.Max(0, line.Children[i].MaxWidth - widths[i]);
                var add = Math.Min(share, room);
                widths[i] += add;
                spare -= add;
                if (add < share) growing.Remove(i);
            }
        }
        return widths;
    }

    private List<Line> Lines(double width)
    {
        var lines = new List<Line>();
        Line? line = null;
        foreach (var child in Children.Where(c => c.IsVisible))
        {
            var w = child.DesiredSize.Width;
            if (line is null || line.Width + ItemSpacing + w > width + 0.5)
            {
                line = new Line();
                lines.Add(line);
            }
            line.Width += (line.Children.Count > 0 ? ItemSpacing : 0) + w;
            line.Height = Math.Max(line.Height, child.DesiredSize.Height);
            line.Children.Add(child);
        }
        return lines;
    }

    private sealed class Line
    {
        public List<Control> Children { get; } = [];
        public double Width { get; set; }
        public double Height { get; set; }
    }
}
