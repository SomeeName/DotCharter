using Avalonia.Controls;

namespace DotCharter.UI.Controls;

/// <summary>
///     The width of the label column left of the chart, in one place. The main
///     timeline's gutter, the song map's caption cell and every stacked track's
///     header all use it, because each of those columns sits left of a chart
///     that has to start at the same x: a stacked row whose header is wider
///     than the main gutter shows every note that many pixels late. Markup
///     reads <see cref="Column" /> through <c>x:Static</c>; tests read
///     <see cref="Width" />.
/// </summary>
public static class TimelineGutterMetrics
{
    /// <summary>Wide enough for a string letter ("C#", "Eb") with its number,
    /// and for the short row labels in English, German and Japanese.</summary>
    public const double Width = 56;

    /// <summary>The same number as a grid column width.</summary>
    public static GridLength Column { get; } = new(Width);
}
