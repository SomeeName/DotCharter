using Avalonia;
using DotCharter.Analysis.Features;

namespace DotCharter.UI.Editing.StemPitch;

/// <summary>
///     Where things sit in the stem pitch lane: one row per semitone from <see cref="Low" /> (bottom) to
///     <see cref="High" /> (top) inside the lane's rectangle, and the timeline's own time-to-x mapping, so the lane moves
///     with the beat map and the zoom. Pure: the layer draws with it and the pointer hit-tests with it.
/// </summary>
public sealed class StemPitchLaneGeometry
{
    /// <summary>How near a mark's centre a click must land, in pixels.</summary>
    public const double MarkHitRadiusPx = 7;

    public float Top { get; private set; }
    public float Height { get; private set; }
    public int Low { get; private set; } = 28;
    public int High { get; private set; } = 76;
    public double ViewStartMs { get; private set; }
    public double PixelsPerMs { get; private set; } = 0.1;

    /// <summary>The height of one semitone row.</summary>
    public float RowHeight => Height / Math.Max(1, High - Low + 1);

    /// <summary>Sets the lane's rectangle, its semitone range and the timeline's view.</summary>
    public void Set(float top, float height, int low, int high, double viewStartMs, double pixelsPerMs)
    {
        Top = top;
        Height = height;
        Low = Math.Min(low, high);
        High = Math.Max(low, high);
        ViewStartMs = viewStartMs;
        PixelsPerMs = pixelsPerMs;
    }

    /// <summary>The y of a (fractional) pitch: the middle of its row.</summary>
    public float Y(double pitch) => (float)(Top + (High + 0.5 - pitch) * RowHeight);

    /// <summary>The pitch under <paramref name="y" /> (fractional MIDI; a row's middle is a whole note).</summary>
    public double PitchAt(double y) => High + 0.5 - (y - Top) / RowHeight;

    /// <summary>The x of a chart time, as every timeline layer maps it.</summary>
    public float X(double ms) => (float)((ms - ViewStartMs) * PixelsPerMs);

    /// <summary>The chart time under <paramref name="x" />.</summary>
    public double MsAt(double x) => ViewStartMs + x / PixelsPerMs;

    /// <summary>True when <paramref name="y" /> is inside the lane.</summary>
    public bool Contains(double y) => Height > 0 && y >= Top && y < Top + Height;

    /// <summary>Where a mark is drawn: at its time, on its pitch's row (clamped into the lane).</summary>
    public Point MarkCentre(StemPitchMark mark) => new(X(mark.Ms), Y(Math.Clamp(mark.Midi, Low, High)));

    /// <summary>The index of the mark nearest <paramref name="point" /> within <see cref="MarkHitRadiusPx" />, or -1.</summary>
    public int MarkAt(IReadOnlyList<StemPitchMark> marks, Point point)
    {
        ArgumentNullException.ThrowIfNull(marks);
        var best = -1;
        var bestD = MarkHitRadiusPx * MarkHitRadiusPx;
        for (var i = 0; i < marks.Count; i++)
        {
            var c = MarkCentre(marks[i]);
            var dx = c.X - point.X;
            var dy = c.Y - point.Y;
            var d = dx * dx + dy * dy;
            if (d > bestD) continue;
            bestD = d;
            best = i;
        }

        return best;
    }

    /// <summary>
    ///     The semitones a lane shows for strings tuned to <paramref name="openMidis" />: from a semitone under the lowest
    ///     open string to two octaves and a semitone over the highest, clamped to the pitch track's notes.
    /// </summary>
    public static (int Low, int High) RowsFor(IEnumerable<int> openMidis)
    {
        var open = openMidis.ToList();
        if (open.Count == 0) return (28, 76);
        var low = Math.Max(StemPitchTrackOptions.Default.MinMidi, open.Min() - 1);
        var high = Math.Min(StemPitchTrackOptions.Default.MaxMidi, open.Max() + 25);
        return (low, high);
    }
}
