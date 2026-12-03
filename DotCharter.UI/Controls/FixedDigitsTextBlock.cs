using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace DotCharter.UI.Controls;

/// <summary>
///     A read-out that changes while you drag (the toolbar's speed, "70 %" to
///     "200 %") and keeps ONE width while it does, so the buttons beside it do not
///     move.
/// </summary>
/// <remarks>
///     It measures as wide as its text would be with <see cref="Digits" /> digits,
///     each the font's widest digit glyph, and right-aligns the real text in that
///     box. Built from its own text, so the percent sign and the space before it
///     come from whatever culture formatted the value: German "70 %", Japanese
///     "70%" — no per-language width to keep in step.
/// </remarks>
public sealed class FixedDigitsTextBlock : TextBlock
{
    public static readonly StyledProperty<int> DigitsProperty =
        AvaloniaProperty.Register<FixedDigitsTextBlock, int>(nameof(Digits), 3);

    private const string DigitGlyphs = "0123456789";

    private readonly TextBlock _probe = new();

    // The widest digit, worked out once per font rather than on every drag frame.
    private (FontFamily, double, FontWeight, FontStyle)? _widestFor;
    private char _widest = '0';

    public FixedDigitsTextBlock() => TextAlignment = TextAlignment.Right;

    /// <summary>How many digits the widest value has (3 for "200 %").</summary>
    public int Digits { get => GetValue(DigitsProperty); set => SetValue(DigitsProperty, value); }

    protected override Type StyleKeyOverride => typeof(TextBlock);

    /// <summary>
    ///     The text the box is sized for: the first run of digits padded to
    ///     <paramref name="digits" />, and every digit swapped for <paramref name="widest" />.
    ///     A text with no digit at all comes back as it is.
    /// </summary>
    public static string WidestForm(string text, int digits, char widest)
    {
        var first = text.IndexOfAny(DigitGlyphs.ToCharArray());
        if (first < 0) return text;
        var end = first;
        while (end < text.Length && char.IsAsciiDigit(text[end])) end++;
        var run = Math.Max(end - first, digits);
        var rest = text[end..].Select(c => char.IsAsciiDigit(c) ? widest : c);
        return text[..first] + new string(widest, run) + new string([.. rest]);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var own = base.MeasureOverride(availableSize);
        var sample = WidestForm(Text ?? "", Digits, WidestDigit());
        return own.WithWidth(Math.Max(own.Width, Probe(sample).Width));
    }

    private char WidestDigit()
    {
        var font = (FontFamily, FontSize, FontWeight, FontStyle);
        if (_widestFor == font) return _widest;
        _widest = DigitGlyphs.MaxBy(d => Probe(d.ToString()).Width);
        _widestFor = font;
        return _widest;
    }

    private Size Probe(string text)
    {
        _probe.FontFamily = FontFamily;
        _probe.FontSize = FontSize;
        _probe.FontWeight = FontWeight;
        _probe.FontStyle = FontStyle;
        _probe.FontStretch = FontStretch;
        _probe.LetterSpacing = LetterSpacing;
        _probe.Text = text;
        _probe.Measure(Size.Infinity);
        return _probe.DesiredSize;
    }
}
