using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using DotCharter.Services.Editing.Catalog;
using DotCharter.UI.Controls.Themes;

namespace DotCharter.UI.Controls.InspectorV3;

/// <summary>
///     The v3 Riff library's preview, as the design draws it: a dark well with one line per string, the high
///     string on top the way a tab reads, and each sound's fret number in the design's muted text colour, standing on a
///     patch of the well so the line breaks around it. Beats run left to right over the riff's length. It repaints only when
///     <see cref="Entry" /> or a brush changes, and subscribes to nothing.
/// </summary>
public sealed class InspectorV3RiffPreview : Control
{
    public static readonly StyledProperty<PhraseCatalogEntry?> EntryProperty =
        AvaloniaProperty.Register<InspectorV3RiffPreview, PhraseCatalogEntry?>(nameof(Entry));

    public static readonly StyledProperty<IBrush?> BackgroundProperty =
        AvaloniaProperty.Register<InspectorV3RiffPreview, IBrush?>(nameof(Background));

    public static readonly StyledProperty<IBrush?> LineBrushProperty =
        AvaloniaProperty.Register<InspectorV3RiffPreview, IBrush?>(nameof(LineBrush));

    private const double Inset = 8;
    private const double FontSize = 12;

    /// <summary>The room between two numbers on one string: the backing box's 2 px each side plus a hair.</summary>
    private const double LabelGap = 5;
    private const double CornerRadius = 6;

    public static readonly StyledProperty<IBrush?> TextBrushProperty =
        AvaloniaProperty.Register<InspectorV3RiffPreview, IBrush?>(nameof(TextBrush));

    static InspectorV3RiffPreview() =>
        AffectsRender<InspectorV3RiffPreview>(EntryProperty, BackgroundProperty, LineBrushProperty, TextBrushProperty);

    public PhraseCatalogEntry? Entry
    {
        get => GetValue(EntryProperty);
        set => SetValue(EntryProperty, value);
    }

    public IBrush? Background
    {
        get => GetValue(BackgroundProperty);
        set => SetValue(BackgroundProperty, value);
    }

    public IBrush? LineBrush
    {
        get => GetValue(LineBrushProperty);
        set => SetValue(LineBrushProperty, value);
    }

    /// <summary>The fret numbers' colour: the design prints every string's numbers in its muted text colour.</summary>
    public IBrush? TextBrush
    {
        get => GetValue(TextBrushProperty);
        set => SetValue(TextBrushProperty, value);
    }

    /// <summary>Where a sound at <paramref name="beats" /> sits across a preview <paramref name="width" /> wide: the
    /// riff's length spans the lines' inset width.</summary>
    internal static double XOf(double beats, double length, double width) =>
        Inset + 4 + Math.Clamp(beats / Math.Max(1.0, length), 0, 1) * Math.Max(0, width - 2 * Inset - 24);

    /// <summary>The line of string <paramref name="stringIndex" /> (0 = the low string) on a preview
    /// <paramref name="height" /> high with <paramref name="strings" /> strings: the high string on top.</summary>
    internal static double YOf(int stringIndex, int strings, double height)
    {
        var gap = (height - 8) / strings;
        var row = strings - 1 - Math.Clamp(stringIndex, 0, strings - 1);
        return 4 + gap / 2 + gap * row;
    }

    public override void Render(DrawingContext context)
    {
        var size = Bounds.Size;
        context.DrawRectangle(Background, null, new RoundedRect(new Rect(size), CornerRadius));
        if (Entry is not { } entry || size.Width < 4 * Inset || size.Height < 16) return;

        var strings = Math.Max(1, entry.Source.StringCount);
        var line = new Pen(LineBrush, 1);
        for (var s = 0; s < strings; s++)
        {
            var y = YOf(s, strings, size.Height);
            context.DrawLine(line, new Point(Inset, y), new Point(size.Width - Inset, y));
        }

        var labels = entry.Payload.Notes.Select(n => (n.StringIndex, n.Fret, Beats: n.Position.DoubleValue))
            .Concat(entry.Payload.Chords.SelectMany(c => c.ChordNotes.Select(n => (n.StringIndex, n.Fret, Beats: c.Position.DoubleValue))))
            .OrderBy(l => l.Beats)
            .Select(l => (l.StringIndex, X: XOf(l.Beats, entry.LengthInBeats, size.Width), Text: TextOf(l.Fret)))
            .ToList();
        var lefts = Lefts([.. labels.Select(l => (l.StringIndex, l.X, l.Text.Width))]);
        for (var i = 0; i < labels.Count; i++)
        {
            var (stringIndex, _, text) = labels[i];
            var x = lefts[i];
            var y = YOf(stringIndex, strings, size.Height);
            context.FillRectangle(Background ?? Brushes.Transparent, new Rect(x - 2, y - 7, text.Width + 4, 14));
            context.DrawText(text, new Point(x, y - text.Height / 2));
        }
    }

    /// <summary>
    ///     Where each fret number starts, given in time order: at its sound's place, or just after the number before it on
    ///     the same string when the two would touch, so close sounds read "0 10", never one number printed over another.
    /// </summary>
    internal static double[] Lefts(IReadOnlyList<(int StringIndex, double X, double Width)> labels)
    {
        var lefts = new double[labels.Count];
        var ends = new Dictionary<int, double>();
        for (var i = 0; i < labels.Count; i++)
        {
            var (stringIndex, x, width) = labels[i];
            var left = ends.TryGetValue(stringIndex, out var end) ? Math.Max(x, end + LabelGap) : x;
            lefts[i] = left;
            ends[stringIndex] = left + width;
        }

        return lefts;
    }

    private FormattedText TextOf(int fret) => ChartTheme.GetCachedText(fret.ToString(System.Globalization.CultureInfo.InvariantCulture), FontSize,
        TextBrush as ISolidColorBrush ?? Brushes.Gray, false);
}
