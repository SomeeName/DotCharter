using Avalonia;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Input;
using Avalonia.Media;
using DotCharter.Tone.Audio.Equalizer;

namespace DotCharter.UI.Controls.InspectorV3;

/// <summary>
///     The v3 Mixer's EQ response, drawn as the design draws it: a dark well with a grid line at each decade step, the
///     +12 / 0 / −12 dB lines labelled on the left, 20 / 200 / 2k / 20k under it, the summed response in the accent and
///     one dot per band in the band's colour (the selected one larger). A press on a dot selects and drags that band;
///     a press anywhere else moves the selected band there. Every value goes through <see cref="EqCurve" />, and edits
///     are reported through <see cref="BandChanged" />, so the view model pushes them to the engine as the classic plot's do.
/// </summary>
public sealed class InspectorV3EqGraph : Control
{
    public static readonly StyledProperty<EqSection?> SectionProperty =
        AvaloniaProperty.Register<InspectorV3EqGraph, EqSection?>(nameof(Section));

    public static readonly StyledProperty<int> SelectedBandProperty = AvaloniaProperty.Register<InspectorV3EqGraph, int>(nameof(SelectedBand));

    public static readonly StyledProperty<bool> IsLiveProperty = AvaloniaProperty.Register<InspectorV3EqGraph, bool>(nameof(IsLive), true);

    /// <summary>The graph's own height before the panel gives it spare room (the design's 96 px).</summary>
    public const double BaseHeight = 96;

    /// <summary>The design's band colours, in band order.</summary>
    public static readonly Color[] BandColors =
    [
        Color.Parse("#4B8DFF"), Color.Parse("#38C95A"), Color.Parse("#6FB3FF"), Color.Parse("#FF9A2E"), Color.Parse("#EF5350"),
        Color.Parse("#C26BFF")
    ];

    /// <summary>A band index to its dot's brush, for the band chips.</summary>
    public static readonly IValueConverter BandBrush =
        new FuncValueConverter<int, IBrush>(index => new SolidColorBrush(BandColors[Math.Clamp(index, 0, BandColors.Length - 1)]));

    private const double Left = 40;
    private const double RightPad = 10;
    private const double Points = 160;
    private static readonly double[] GridHz = [20, 50, 100, 200, 500, 1000, 2000, 5000, 10000, 20000];
    private static readonly IBrush Well = new SolidColorBrush(Color.Parse("#101216"));
    private static readonly Pen GridPen = new(new SolidColorBrush(Color.Parse("#2C323D")));
    private static readonly IBrush LabelBrush = new SolidColorBrush(Color.Parse("#A6AFBE"));
    private static readonly Pen CurvePen = new(new SolidColorBrush(Color.Parse("#9CC2FF")), 2, lineJoin: PenLineJoin.Round);
    private static readonly Pen DotPen = new(new SolidColorBrush(Color.Parse("#101216")));

    private int? _dragging;
    private EqBand _dragOrigin;
    private double _dragOriginY;

    static InspectorV3EqGraph() => AffectsRender<InspectorV3EqGraph>(SectionProperty, SelectedBandProperty, IsLiveProperty);

    public InspectorV3EqGraph()
    {
        ClipToBounds = true;
        Cursor = new Cursor(StandardCursorType.Cross);
    }

    public EqSection? Section
    {
        get => GetValue(SectionProperty);
        set => SetValue(SectionProperty, value);
    }

    public int SelectedBand
    {
        get => GetValue(SelectedBandProperty);
        set => SetValue(SelectedBandProperty, value);
    }

    /// <summary>False draws the graph without handles taking presses (the engine has no parametric EQ).</summary>
    public bool IsLive
    {
        get => GetValue(IsLiveProperty);
        set => SetValue(IsLiveProperty, value);
    }

    /// <summary>A press, a drag or a double-click changed a band, with its index.</summary>
    public event EventHandler<int>? BandChanged;

    /// <summary>A press picked a band, with its index.</summary>
    public event EventHandler<int>? BandSelected;

    private double Right => Math.Max(Left + 1, Bounds.Width - RightPad);

    private double Mid => Bounds.Height / 2 - 6;

    /// <summary>The x of a frequency: log from 20 Hz at the left line to 20 kHz at the right.</summary>
    internal double XOf(double frequencyHz) => Left + EqCurve.FrequencyToNormalized(frequencyHz) * (Right - Left);

    /// <summary>The y of a gain: +12 dB at the top line, −12 dB at the bottom one, clamped to the well.</summary>
    internal double YOf(double gainDb) => Math.Clamp(Mid - gainDb / 12 * (Mid - 14), 4, Bounds.Height - 18);

    private double GainAt(double y) => (Mid - y) / Math.Max(1, Mid - 14) * 12;

    protected override Size MeasureOverride(Size availableSize) => new(0, BaseHeight);

    public override void Render(DrawingContext context)
    {
        var w = Bounds.Width;
        var h = Bounds.Height;
        if (w < 2 || h < 2) return;
        context.DrawRectangle(Well, null, new Rect(0, 0, w, h), 6, 6);
        foreach (var hz in GridHz) context.DrawLine(GridPen, new Point(XOf(hz), 8), new Point(XOf(hz), h - 20));
        foreach (var (y, label) in new[] { (14.0, "+12"), (Mid, "  0"), (h - 26, "−12") })
        {
            context.DrawLine(GridPen, new Point(Left, y), new Point(Right, y));
            Text(context, label, 4, y - 8, TextAlignment.Left);
        }
        Text(context, "20", XOf(20), h - 17, TextAlignment.Left);
        Text(context, "200", XOf(200), h - 17, TextAlignment.Center);
        Text(context, "2k", XOf(2000), h - 17, TextAlignment.Center);
        Text(context, "20k", XOf(20000), h - 17, TextAlignment.Right);
        if (Section is not { } section) return;
        var response = EqCurve.Response(section.AudibleBands, (int)Points);
        var geometry = new StreamGeometry();
        using (var g = geometry.Open())
        {
            for (var i = 0; i < response.Length; i++)
            {
                var x = Left + i / (Points - 1) * (Right - Left);
                var point = new Point(x, YOf(response[i]));
                if (i == 0) g.BeginFigure(point, false);
                else g.LineTo(point);
            }
            g.EndFigure(false);
        }
        context.DrawGeometry(null, CurvePen, geometry);
        for (var i = 0; i < section.Bands.Count && i < BandColors.Length; i++)
        {
            var band = section.Bands[i];
            var r = i == SelectedBand ? 7 : 5;
            var fill = new SolidColorBrush(BandColors[i], band.Enabled ? 1 : 0.45);
            context.DrawEllipse(fill, DotPen, new Point(XOf(band.FrequencyHz), YOf(band.HasGain ? band.GainDb : 0)), r, r);
        }
    }

    private static void Text(DrawingContext context, string text, double x, double y, TextAlignment align)
    {
        var formatted = new FormattedText(text, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface(new FontFamily("JetBrains Mono, Cascadia Mono, Consolas, monospace")), 12, LabelBrush);
        var left = align switch
        {
            TextAlignment.Center => x - formatted.Width / 2,
            TextAlignment.Right => x - formatted.Width,
            _ => x
        };
        context.DrawText(formatted, new Point(left, y));
    }

    /// <summary>The band a press at <paramref name="point" /> takes: a dot within 12 px, else the selected band.</summary>
    internal int Grab(Point point)
    {
        if (Section is not { Bands.Count: > 0 } section) return -1;
        var best = -1;
        var bestDistance = 12.0 * 12.0;
        for (var i = 0; i < section.Bands.Count; i++)
        {
            var band = section.Bands[i];
            var dx = XOf(band.FrequencyHz) - point.X;
            var dy = YOf(band.HasGain ? band.GainDb : 0) - point.Y;
            if (dx * dx + dy * dy > bestDistance) continue;
            bestDistance = dx * dx + dy * dy;
            best = i;
        }
        return best >= 0 ? best : Math.Clamp(SelectedBand, 0, section.Bands.Count - 1);
    }

    /// <summary>The pointer in <see cref="EqCurve" />'s 0..1 space.</summary>
    private (double X, double Y) Normalize(Point point) =>
        ((point.X - Left) / (Right - Left), EqCurve.GainDbToNormalized(GainAt(point.Y)));

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!IsLive || Section is not { } section) return;
        var point = e.GetPosition(this);
        var index = Grab(point);
        if (index < 0) return;
        SelectedBand = index;
        BandSelected?.Invoke(this, index);
        if (e.ClickCount >= 2)
        {
            section.ResetBand(index);
            BandChanged?.Invoke(this, index);
            InvalidateVisual();
            e.Handled = true;
            return;
        }
        _dragging = index;
        _dragOrigin = section.Bands[index];
        _dragOriginY = Normalize(point).Y;
        e.Pointer.Capture(this);
        Drag(section, index, point);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_dragging is not { } index || Section is not { } section) return;
        Drag(section, index, e.GetPosition(this));
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_dragging is null) return;
        _dragging = null;
        e.Pointer.Capture(null);
        e.Handled = true;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        _dragging = null;
    }

    private void Drag(EqSection section, int index, Point point)
    {
        var (nx, ny) = Normalize(point);
        section.SetBand(index, EqCurve.Drag(_dragOrigin, nx, ny, _dragOriginY));
        BandChanged?.Invoke(this, index);
        InvalidateVisual();
    }
}
