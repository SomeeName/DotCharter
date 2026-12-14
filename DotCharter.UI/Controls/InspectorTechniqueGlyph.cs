using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;

namespace DotCharter.UI.Controls;

/// <summary>
///     One technique icon of the Inspector v2 dense table (palm mute, hammer-on, vibrato ...), drawn as a
///     16 × 16 line icon in the inherited text colour. The icons follow the prototype's; the dashed ones
///     (palm mute, pinch harmonic) tell themselves apart from their solid twins by the dash.
/// </summary>
public sealed class InspectorTechniqueGlyph : Control
{
    public static readonly StyledProperty<string?> GlyphProperty =
        AvaloniaProperty.Register<InspectorTechniqueGlyph, string?>(nameof(Glyph));

    public static readonly StyledProperty<IBrush?> ForegroundProperty =
        TextElement.ForegroundProperty.AddOwner<InspectorTechniqueGlyph>();

    static InspectorTechniqueGlyph() => AffectsRender<InspectorTechniqueGlyph>(GlyphProperty, ForegroundProperty);

    public string? Glyph
    {
        get => GetValue(GlyphProperty);
        set => SetValue(GlyphProperty, value);
    }

    public IBrush? Foreground
    {
        get => GetValue(ForegroundProperty);
        set => SetValue(ForegroundProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize) => new(14, 14);

    public override void Render(DrawingContext context)
    {
        if (Glyph is not { } key || !InspectorTechniqueGlyphs.Paths.TryGetValue(key, out var data)) return;
        var scale = Math.Min(Bounds.Width, Bounds.Height) / 16;
        var pen = new Pen(Foreground ?? Brushes.Gray, 1.4 / scale, lineCap: PenLineCap.Round)
        {
            DashStyle = InspectorTechniqueGlyphs.Dashed.Contains(key) ? new DashStyle([1.7, 1.3], 0) : null
        };
        using (context.PushTransform(Matrix.CreateScale(scale, scale)))
            context.DrawGeometry(null, pen, StreamGeometry.Parse(data));
    }
}

/// <summary>The path data of each technique icon on a 16 × 16 grid, keyed as the Sound view model names them.</summary>
public static class InspectorTechniqueGlyphs
{
    public static IReadOnlyDictionary<string, string> Paths { get; } = new Dictionary<string, string>
    {
        ["Palm"] = "M3,8 A5,5 0 1 1 13,8 A5,5 0 1 1 3,8 Z",
        ["FretHand"] = "M4,4 L12,12 M12,4 L4,12",
        ["Hammer"] = "M2.5,12.5 H6 A3,3 0 0 0 9,9.5 V3 M6,6 L9,3 L12,6",
        ["Pull"] = "M2.5,3.5 H6 A3,3 0 0 1 9,6.5 V13 M6,10 L9,13 L12,10",
        ["Tap"] = "M8,2 V8 M5.5,5.5 L8,8 L10.5,5.5 M6,12 A2,2 0 1 1 10,12 A2,2 0 1 1 6,12 Z",
        ["Natural"] = "M8,2.5 L13.5,8 L8,13.5 L2.5,8 Z",
        ["Pinch"] = "M8,2.5 L13.5,8 L8,13.5 L2.5,8 Z",
        ["Pop"] = "M3,13.5 H13 M8,11.5 V3 M5,6 L8,3 L11,6",
        ["Slap"] = "M2.5,5 H13.5 M5,8 V12.5 M8,8 V13.5 M11,8 V12.5",
        ["Accent"] = "M5,4 L11,8 L5,12",
        ["Tremolo"] = "M2.5,12 L5.5,4 M6.5,12 L9.5,4 M10.5,12 L13.5,4",
        ["Vibrato"] = "M1.5,9 C2.6,6.6 3.6,6.6 4.7,9 S6.8,11.4 7.9,9 S10,6.6 11.1,9 S13.2,11.4 14.3,9",
        ["LinkNext"] = "M2.5,11 C4.5,5.5 11.5,5.5 13.5,11 M1.3,12 A1.2,1.2 0 1 1 3.7,12 A1.2,1.2 0 1 1 1.3,12 Z " +
                       "M12.3,12 A1.2,1.2 0 1 1 14.7,12 A1.2,1.2 0 1 1 12.3,12 Z",
        ["Slide"] = "M2.5,12.5 L12.5,4 M8,3.5 H12.5 V8",
        ["PassOther"] = "M2,8 H11 M8,5 L11,8 L8,11 M13.5,3 V13",
        ["Ignore"] = "M2.5,8 A5.5,5.5 0 1 1 13.5,8 A5.5,5.5 0 1 1 2.5,8 Z M4.1,11.9 L11.9,4.1",
        ["Ghost"] = "M3,8 A5,5 0 1 1 13,8 A5,5 0 1 1 3,8 Z M6,8 A2,2 0 1 1 10,8 A2,2 0 1 1 6,8 Z"
    };

    /// <summary>The icons drawn dashed.</summary>
    public static IReadOnlySet<string> Dashed { get; } = new HashSet<string> { "Palm", "Pinch" };
}
