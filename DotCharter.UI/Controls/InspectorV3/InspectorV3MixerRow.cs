using Avalonia;
using Avalonia.Controls;

namespace DotCharter.UI.Controls.InspectorV3;

/// <summary>
///     One lying mixer strip as a compact row: name, fader, value and the buttons, in that child order. While the fader
///     keeps <see cref="MinFader" /> px they share one line; with less room the buttons go under the fader, and with less
///     still the name takes a line of its own above the fader. The name is never cut: its column is the wider of its own
///     text and <see cref="NameWidth" /> (the longest name of the list, so the faders line up).
/// </summary>
public sealed class InspectorV3MixerRow : Panel
{
    public static readonly StyledProperty<double> NameWidthProperty = AvaloniaProperty.Register<InspectorV3MixerRow, double>(nameof(NameWidth));

    public static readonly StyledProperty<double> SpacingProperty = AvaloniaProperty.Register<InspectorV3MixerRow, double>(nameof(Spacing), 8);

    /// <summary>The narrowest fader the row keeps on a line beside other parts.</summary>
    public const double MinFader = 90;

    static InspectorV3MixerRow() => AffectsMeasure<InspectorV3MixerRow>(NameWidthProperty, SpacingProperty);

    public double NameWidth
    {
        get => GetValue(NameWidthProperty);
        set => SetValue(NameWidthProperty, value);
    }

    public double Spacing
    {
        get => GetValue(SpacingProperty);
        set => SetValue(SpacingProperty, value);
    }

    /// <summary>How many lines the last layout took: 1, 2 (buttons under the fader) or 3 (the name above as well).</summary>
    public int Lines { get; private set; } = 1;

    protected override Size MeasureOverride(Size availableSize)
    {
        if (Children.Count < 4) return default;
        foreach (var child in Children) child.Measure(Size.Infinity);
        var (name, fader, value, buttons) = (Children[0].DesiredSize, Children[1].DesiredSize, Children[2].DesiredSize, Children[3].DesiredSize);
        var nameWidth = Math.Max(name.Width, NameWidth);
        var width = double.IsInfinity(availableSize.Width) ? nameWidth + MinFader * 2 + value.Width + buttons.Width + 3 * Spacing : availableSize.Width;
        Lines = LinesFor(width, nameWidth, value.Width, buttons.Width, Spacing);
        var line = Math.Max(Math.Max(name.Height, fader.Height), Math.Max(value.Height, buttons.Height));
        var height = Lines switch
        {
            1 => line,
            2 => Math.Max(Math.Max(name.Height, fader.Height), value.Height) + Spacing / 2 + buttons.Height,
            _ => name.Height + Math.Max(fader.Height, value.Height) + buttons.Height + Spacing
        };
        return new Size(double.IsInfinity(availableSize.Width) ? width : Math.Min(width, availableSize.Width), height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (Children.Count < 4) return finalSize;
        var (name, fader, value, buttons) = (Children[0], Children[1], Children[2], Children[3]);
        var nameWidth = Math.Max(name.DesiredSize.Width, NameWidth);
        var valueWidth = value.DesiredSize.Width;
        var buttonsWidth = buttons.DesiredSize.Width;
        Lines = LinesFor(finalSize.Width, nameWidth, valueWidth, buttonsWidth, Spacing);
        switch (Lines)
        {
            case 1:
            {
                var h = finalSize.Height;
                var faderWidth = finalSize.Width - nameWidth - valueWidth - buttonsWidth - 3 * Spacing;
                Place(name, 0, 0, nameWidth, h);
                Place(fader, nameWidth + Spacing, 0, faderWidth, h);
                Place(value, nameWidth + Spacing * 2 + faderWidth, 0, valueWidth, h);
                Place(buttons, finalSize.Width - buttonsWidth, 0, buttonsWidth, h);
                break;
            }
            case 2:
            {
                var h = Math.Max(Math.Max(name.DesiredSize.Height, fader.DesiredSize.Height), value.DesiredSize.Height);
                var faderWidth = finalSize.Width - nameWidth - valueWidth - 2 * Spacing;
                Place(name, 0, 0, nameWidth, h);
                Place(fader, nameWidth + Spacing, 0, faderWidth, h);
                Place(value, finalSize.Width - valueWidth, 0, valueWidth, h);
                Place(buttons, nameWidth + Spacing, h + Spacing / 2, buttonsWidth, buttons.DesiredSize.Height);
                break;
            }
            default:
            {
                var top = name.DesiredSize.Height;
                var h = Math.Max(fader.DesiredSize.Height, value.DesiredSize.Height);
                Place(name, 0, 0, finalSize.Width, top);
                Place(fader, 0, top + Spacing / 2, Math.Max(0, finalSize.Width - valueWidth - Spacing), h);
                Place(value, finalSize.Width - valueWidth, top + Spacing / 2, valueWidth, h);
                Place(buttons, 0, top + h + Spacing, buttonsWidth, buttons.DesiredSize.Height);
                break;
            }
        }
        return finalSize;
    }

    /// <summary>How many lines a row <paramref name="width" /> wide needs for parts of these widths.</summary>
    public static int LinesFor(double width, double name, double value, double buttons, double spacing) =>
        width - name - value - buttons - 3 * spacing >= MinFader ? 1
        : width - name - value - 2 * spacing >= MinFader ? 2
        : 3;

    private static void Place(Control child, double x, double y, double width, double height) =>
        child.Arrange(new Rect(x, y, Math.Max(0, width), height));
}
