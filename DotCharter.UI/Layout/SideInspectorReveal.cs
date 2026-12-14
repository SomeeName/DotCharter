using DotCharter.UI.Constants;

namespace DotCharter.UI.Layout;

/// <summary>
///     Keeps the selected note out from under the side Inspector's overlay: the chart time a
///     timeline pan should put at the view anchor so the note sits left of the panel. Pure, so
///     it maps through the same anchor column as every hit-tester.
/// </summary>
public static class SideInspectorReveal
{
    /// <summary>How far left of the panel's edge a revealed note lands, in screen px.</summary>
    public const double MarginPx = 96;

    /// <summary>
    ///     The new view anchor (ms) that brings a note at <paramref name="noteMs" /> left of
    ///     <paramref name="visibleRightPx" /> (the panel's left edge in chart pixels), or null when
    ///     the note is already clear of it.
    /// </summary>
    public static double? AnchorKeepingVisible(double noteMs, double anchorMs, double pixelsPerMs, double visibleRightPx)
    {
        if (pixelsPerMs <= 0 || visibleRightPx <= 0 || !double.IsFinite(noteMs)) return null;
        var noteX = ChartEditorConstants.PlayheadX + (noteMs - anchorMs) * pixelsPerMs;
        var limitX = visibleRightPx - MarginPx;
        if (noteX <= limitX) return null;
        var targetX = Math.Max(0, limitX);
        return anchorMs + (noteX - targetX) / pixelsPerMs;
    }
}
