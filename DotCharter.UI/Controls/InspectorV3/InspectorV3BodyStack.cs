using Avalonia;
using Avalonia.Controls;

namespace DotCharter.UI.Controls.InspectorV3;

/// <summary>
///     A body and the findings strip under it, as the design's dense layout places them: the strip follows the body's
///     content right under it and reaches the bottom only once the body fills the height and scrolls. The first child is
///     the body, every other child stacks under it at its own height.
/// </summary>
public sealed class InspectorV3BodyStack : Panel
{
    protected override Size MeasureOverride(Size availableSize)
    {
        if (Children.Count == 0) return default;
        var under = 0.0;
        var width = 0.0;
        foreach (var child in Children.Skip(1))
        {
            child.Measure(new Size(availableSize.Width, double.PositiveInfinity));
            under += child.DesiredSize.Height;
            width = Math.Max(width, child.DesiredSize.Width);
        }
        var body = Children[0];
        body.Measure(new Size(availableSize.Width, Math.Max(0, availableSize.Height - under)));
        return new Size(Math.Max(width, body.DesiredSize.Width), body.DesiredSize.Height + under);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (Children.Count == 0) return finalSize;
        var under = Children.Skip(1).Sum(c => c.DesiredSize.Height);
        var body = Children[0];
        var y = Math.Min(body.DesiredSize.Height, Math.Max(0, finalSize.Height - under));
        body.Arrange(new Rect(0, 0, finalSize.Width, y));
        foreach (var child in Children.Skip(1))
        {
            child.Arrange(new Rect(0, y, finalSize.Width, child.DesiredSize.Height));
            y += child.DesiredSize.Height;
        }
        return finalSize;
    }
}
