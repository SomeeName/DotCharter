using Avalonia;
using Avalonia.Controls;

namespace DotCharter.UI.Controls;

/// <summary>
///     Two children stacked: the first (the pinned part, usually a <see cref="ScrollViewer" />) takes the
///     height it asks for but never more than <see cref="PinShare" /> of the panel, and the second takes the
///     rest. So whatever the first holds, the top of the second stays on screen: the Inspector's side
///     layouts keep the shape in view above their tabs or scrolling sections, and on a short panel the
///     shape scrolls inside its own share instead of pushing the rest below the fold.
/// </summary>
public sealed class PinnedSplitPanel : Panel
{
    public static readonly StyledProperty<double> PinShareProperty =
        AvaloniaProperty.Register<PinnedSplitPanel, double>(nameof(PinShare), 0.6);

    public static readonly StyledProperty<double> SpacingProperty =
        AvaloniaProperty.Register<PinnedSplitPanel, double>(nameof(Spacing));

    static PinnedSplitPanel() => AffectsMeasure<PinnedSplitPanel>(PinShareProperty, SpacingProperty);

    /// <summary>The largest part of the height the first child may take (0–1).</summary>
    public double PinShare
    {
        get => GetValue(PinShareProperty);
        set => SetValue(PinShareProperty, value);
    }

    /// <summary>The gap between the two children.</summary>
    public double Spacing
    {
        get => GetValue(SpacingProperty);
        set => SetValue(SpacingProperty, value);
    }

    /// <summary>The first child's height out of <paramref name="height" />, given what it asked for.</summary>
    public static double PinHeight(double wanted, double height, double share) =>
        double.IsInfinity(height) ? wanted : Math.Min(wanted, Math.Max(0, height * Math.Clamp(share, 0, 1)));

    protected override Size MeasureOverride(Size availableSize)
    {
        if (Children.Count == 0) return default;
        var pin = Children[0];
        var cap = double.IsInfinity(availableSize.Height) ? double.PositiveInfinity : availableSize.Height * Math.Clamp(PinShare, 0, 1);
        pin.Measure(availableSize.WithHeight(cap));
        var pinHeight = PinHeight(pin.DesiredSize.Height, availableSize.Height, PinShare);
        if (Children.Count < 2) return pin.DesiredSize;
        var rest = Children[1];
        var left = double.IsInfinity(availableSize.Height) ? double.PositiveInfinity : Math.Max(0, availableSize.Height - pinHeight - Spacing);
        rest.Measure(availableSize.WithHeight(left));
        var width = Math.Max(pin.DesiredSize.Width, rest.DesiredSize.Width);
        return new Size(width, double.IsInfinity(availableSize.Height) ? pinHeight + Spacing + rest.DesiredSize.Height : availableSize.Height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (Children.Count == 0) return finalSize;
        var pinHeight = PinHeight(Children[0].DesiredSize.Height, finalSize.Height, PinShare);
        Children[0].Arrange(new Rect(0, 0, finalSize.Width, pinHeight));
        if (Children.Count > 1)
        {
            var top = pinHeight + Spacing;
            Children[1].Arrange(new Rect(0, top, finalSize.Width, Math.Max(0, finalSize.Height - top)));
        }
        return finalSize;
    }
}
