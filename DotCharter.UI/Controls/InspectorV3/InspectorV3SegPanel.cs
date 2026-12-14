using Avalonia;
using Avalonia.Controls;

namespace DotCharter.UI.Controls.InspectorV3;

/// <summary>
///     The design's segmented control in one row: every segment gets an even share of the width but never less than its
///     own caption (CSS <c>grid-auto-columns: minmax(max-content, 1fr)</c>), so no caption is cut. It asks for the sum of
///     its captions, which lets a wrapping row move it under its label when the line is too short.
/// </summary>
public sealed class InspectorV3SegPanel : Panel
{
    protected override Size MeasureOverride(Size availableSize)
    {
        var width = 0.0;
        var height = 0.0;
        foreach (var child in Children)
        {
            child.Measure(Size.Infinity);
            width += child.DesiredSize.Width;
            height = Math.Max(height, child.DesiredSize.Height);
        }
        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var widths = Widths(Children.Select(c => c.DesiredSize.Width).ToArray(), finalSize.Width);
        var x = 0.0;
        for (var i = 0; i < Children.Count; i++)
        {
            Children[i].Arrange(new Rect(x, 0, widths[i], finalSize.Height));
            x += widths[i];
        }
        return finalSize;
    }

    /// <summary>
    ///     Each segment's width: the even share <c>f</c> that fills <paramref name="room" /> when every segment takes
    ///     the larger of <c>f</c> and its caption; with no room to share, each keeps its caption's width.
    /// </summary>
    public static double[] Widths(IReadOnlyList<double> captions, double room)
    {
        var wide = captions.OrderByDescending(w => w).ToList();
        var left = room;
        var share = 0.0;
        for (var i = 0; i < wide.Count; i++)
        {
            share = left / (wide.Count - i);
            if (share >= wide[i]) break;
            left -= wide[i];
            share = 0;
        }
        return [.. captions.Select(w => Math.Max(w, share))];
    }
}
