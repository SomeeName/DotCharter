using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace DotCharter.UI.Controls;

/// <summary>
///     The Tone designer sound card's small EQ curve: one line through <see cref="Values" /> (dB, evenly
///     spaced bands from low to high, as the summary measures them) over a 0 dB line. The scale fits the curve but
///     never shows less than ±<see cref="MinRangeDb" /> dB, so a nearly flat chain reads flat instead of magnified.
///     Draws only; the numbers come from the view model.
/// </summary>
public sealed class SoundSummaryCurve : Control
{
    public const double MinRangeDb = 12;

    public static readonly StyledProperty<IReadOnlyList<double>?> ValuesProperty =
        AvaloniaProperty.Register<SoundSummaryCurve, IReadOnlyList<double>?>(nameof(Values));

    public static readonly StyledProperty<IBrush?> StrokeProperty =
        AvaloniaProperty.Register<SoundSummaryCurve, IBrush?>(nameof(Stroke));

    public static readonly StyledProperty<IBrush?> AxisProperty =
        AvaloniaProperty.Register<SoundSummaryCurve, IBrush?>(nameof(Axis));

    static SoundSummaryCurve() => AffectsRender<SoundSummaryCurve>(ValuesProperty, StrokeProperty, AxisProperty);

    public IReadOnlyList<double>? Values { get => GetValue(ValuesProperty); set => SetValue(ValuesProperty, value); }

    public IBrush? Stroke { get => GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }

    public IBrush? Axis { get => GetValue(AxisProperty); set => SetValue(AxisProperty, value); }

    public override void Render(DrawingContext context)
    {
        var size = Bounds.Size;
        if (size.Width <= 2 || size.Height <= 2) return;
        var mid = size.Height / 2;
        if (Axis is { } axis) context.DrawLine(new Pen(axis, 1), new Point(0, mid), new Point(size.Width, mid));
        if (Values is not { Count: > 1 } values || Stroke is not { } stroke) return;

        var range = Math.Max(MinRangeDb, values.Max(Math.Abs));
        var geometry = new StreamGeometry();
        using (var g = geometry.Open())
        {
            for (var i = 0; i < values.Count; i++)
            {
                var x = i * (size.Width - 1) / (values.Count - 1);
                var y = mid - values[i] / range * (mid - 1);
                if (i == 0) g.BeginFigure(new Point(x, y), false);
                else g.LineTo(new Point(x, y));
            }

            g.EndFigure(false);
        }

        context.DrawGeometry(null, new Pen(stroke, 1.5), geometry);
    }
}
