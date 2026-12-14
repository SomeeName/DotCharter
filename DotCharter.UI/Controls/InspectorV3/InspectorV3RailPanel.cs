using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;

namespace DotCharter.UI.Controls.InspectorV3;

/// <summary>
///     Lays out the v3 rail's buttons. Vertical, they stack at <see cref="ItemExtent" /> each. Horizontal, they share
///     the width: with <see cref="IsEqual" /> each takes the same share (the side dock's top rail), otherwise each takes
///     its own width plus an equal part of what is left (the bottom dock's tab row). A child marked
///     <see cref="IsTrailingProperty" /> (the pin) keeps its own size at the far end. <see cref="Overflows" /> says
///     whether the shared row is narrower than the buttons need.
/// </summary>
public sealed class InspectorV3RailPanel : Panel
{
    public static readonly StyledProperty<Orientation> OrientationProperty =
        AvaloniaProperty.Register<InspectorV3RailPanel, Orientation>(nameof(Orientation), Orientation.Vertical);

    public static readonly StyledProperty<double> ItemExtentProperty =
        AvaloniaProperty.Register<InspectorV3RailPanel, double>(nameof(ItemExtent), 44);

    public static readonly StyledProperty<bool> IsEqualProperty = AvaloniaProperty.Register<InspectorV3RailPanel, bool>(nameof(IsEqual));

    public static readonly AttachedProperty<bool> IsTrailingProperty =
        AvaloniaProperty.RegisterAttached<InspectorV3RailPanel, Control, bool>("IsTrailing");

    public const double Spacing = 2;

    static InspectorV3RailPanel() => AffectsMeasure<InspectorV3RailPanel>(OrientationProperty, ItemExtentProperty, IsEqualProperty);

    public Orientation Orientation
    {
        get => GetValue(OrientationProperty);
        set => SetValue(OrientationProperty, value);
    }

    /// <summary>Each button's height (vertical) or the row's height (horizontal).</summary>
    public double ItemExtent
    {
        get => GetValue(ItemExtentProperty);
        set => SetValue(ItemExtentProperty, value);
    }

    public bool IsEqual
    {
        get => GetValue(IsEqualProperty);
        set => SetValue(IsEqualProperty, value);
    }

    /// <summary>True when the buttons of a horizontal row need more width than it has.</summary>
    public bool Overflows { get; private set; }

    public static bool GetIsTrailing(Control control) => control.GetValue(IsTrailingProperty);

    public static void SetIsTrailing(Control control, bool value) => control.SetValue(IsTrailingProperty, value);

    protected override Size MeasureOverride(Size availableSize)
    {
        var shown = Children.Where(c => c.IsVisible).ToList();
        if (Orientation == Orientation.Vertical)
        {
            var width = double.IsInfinity(availableSize.Width) ? 0 : availableSize.Width;
            foreach (var child in shown) child.Measure(new Size(width, ItemExtent));
            return new Size(width, shown.Count * ItemExtent);
        }
        foreach (var child in shown) child.Measure(new Size(double.PositiveInfinity, ItemExtent));
        var total = double.IsInfinity(availableSize.Width) ? shown.Sum(c => c.DesiredSize.Width) : availableSize.Width;
        Overflows = shown.Sum(c => c.DesiredSize.Width) + Spacing * Math.Max(0, shown.Count - 1) > total + 1;
        return new Size(total, ItemExtent);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var shown = Children.Where(c => c.IsVisible).ToList();
        var trailing = shown.Where(GetIsTrailing).ToList();
        var flex = shown.Except(trailing).ToList();
        if (Orientation == Orientation.Vertical)
        {
            // Down a column the trailing item (the pin) sits at the foot, as the design's margin-top: auto puts it.
            for (var i = 0; i < flex.Count; i++) flex[i].Arrange(new Rect(0, i * ItemExtent, finalSize.Width, ItemExtent));
            var foot = Math.Max(flex.Count * ItemExtent, finalSize.Height - trailing.Count * ItemExtent);
            for (var i = 0; i < trailing.Count; i++) trailing[i].Arrange(new Rect(0, foot + i * ItemExtent, finalSize.Width, ItemExtent));
            return finalSize;
        }
        var room = finalSize.Width - trailing.Sum(c => c.DesiredSize.Width) - Spacing * Math.Max(0, shown.Count - 1);
        var widths = IsEqual
            ? flex.Select(_ => room / Math.Max(1, flex.Count)).ToList()
            : Shared(flex.Select(c => c.DesiredSize.Width).ToList(), room);
        var x = 0.0;
        for (var i = 0; i < flex.Count; i++)
        {
            flex[i].Arrange(new Rect(x, 0, Math.Max(0, widths[i]), finalSize.Height));
            x += widths[i] + Spacing;
        }
        foreach (var child in trailing)
        {
            child.Arrange(new Rect(x, 0, child.DesiredSize.Width, finalSize.Height));
            x += child.DesiredSize.Width + Spacing;
        }
        return finalSize;
    }

    /// <summary>Each width plus an equal part of the room left; when short, every width shrinks in proportion.</summary>
    private static List<double> Shared(List<double> wanted, double room)
    {
        var sum = wanted.Sum();
        if (sum <= 0) return wanted;
        var spare = room - sum;
        return spare >= 0 ? wanted.Select(w => w + spare / wanted.Count).ToList() : wanted.Select(w => w * room / sum).ToList();
    }
}
