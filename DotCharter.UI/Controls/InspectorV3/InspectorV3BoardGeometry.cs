using Avalonia;
using DotCharter.Presentation.Screens.Editor.InspectorV2;

namespace DotCharter.UI.Controls.InspectorV3;

/// <summary>Where a click lands on <see cref="InspectorV3Board" />, lying or upright; pure, so it is tested without a window.</summary>
public static class InspectorV3BoardGeometry
{
    public const double PerFret = 38;
    public const double Gutter = 44;
    public const double Numbers = 20;
    public const double Edge = 6;
    public const double NutY = 20;

    /// <summary>The frets of the whole neck.</summary>
    public const int FullFrets = DotCharter.Core.Fretboard.FretLimits.MaxFret;

    /// <summary>How many frets the lying board shows: every fret of the neck when <paramref name="full" />, else what fits.</summary>
    public static int Count(double width, bool full) => full ? FullFrets : InspectorBoardWindow.Count(width, PerFret);

    /// <summary>The string and fret under <paramref name="point" /> (fret 0 left of the nut), or null off the strings.</summary>
    public static InspectorBoardPick? PickAt(InspectorBoardState state, Size size, int page, Point point, bool edit, bool full = false)
    {
        var n = state.StringCount;
        var rh = (size.Height - Numbers) / n;
        var row = (int)Math.Floor(point.Y / rh);
        if (n == 0 || rh <= 0 || row < 0 || row >= n) return null;
        var count = Count(size.Width, full);
        var first = full ? 1 : InspectorBoardWindow.First(state, count, page);
        var fw = (size.Width - Gutter - Edge) / count;
        var fret = point.X < Gutter ? 0 : first + (int)Math.Floor((point.X - Gutter) / fw);
        return fret > first + count - 1 ? null : new InspectorBoardPick(row, fret, edit);
    }

    /// <summary>The string (column) and fret under <paramref name="point" /> on the upright board, fret 0 above the nut.</summary>
    public static InspectorBoardPick? PickUpright(InspectorBoardState state, Size size, int page, int frets, double gutter, Point point, bool edit)
    {
        var n = state.StringCount;
        var column = (size.Width - gutter - Edge) / n;
        var s = (int)Math.Floor((point.X - gutter) / column);
        if (n == 0 || column <= 0 || s < 0 || s >= n) return null;
        var first = InspectorBoardWindow.First(state, frets, page);
        var fh = (size.Height - NutY - Edge) / frets;
        var fret = point.Y < NutY ? 0 : Math.Min(first + frets - 1, first + (int)Math.Floor((point.Y - NutY) / fh));
        return new InspectorBoardPick(s, fret, edit);
    }
}
