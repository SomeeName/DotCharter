namespace DotCharter.Services.Editing.Tempo;

/// <summary>How the tempo goes from one tempo point to the next.</summary>
public enum TempoTransition
{
    /// <summary>The tempo holds until the next point, then changes in one step.</summary>
    Constant,

    /// <summary>The tempo glides, linear over the music, into the next point's tempo (accel. or rit.).</summary>
    Progressive
}

/// <summary>One tempo point: the beat it sits on, its tempo there, and how the tempo goes on to the next point.</summary>
public readonly record struct TempoPoint(int Beat, double Bpm, TempoTransition Transition);

/// <summary>
///     The tempo points of a beat grid, read off the per-beat tempos. A beat's tempo is the tempo of the gap from it to
///     the next beat, so a tempo change belongs to the first beat of the new tempo. The points are: beat 0, every beat
///     whose tempo differs from the beat before it, and both ends of each ramp. A ramp is a run of beats whose tempo
///     keeps moving the same way, beat after beat, at least twice in a row: what Tempo map ▸ Tempo ramp and a Guitar Pro
///     linear tempo write, and the rule the measure row uses for its "accel. 120 → 140" label. The beats inside a ramp
///     are not points; its first beat is a progressive point and its last beat an ordinary one. Pure.
/// </summary>
public static class TempoPoints
{
    /// <summary>Two tempos this close count as the same (the measure row's rule: float noise is not a change).</summary>
    public const double BpmEpsilon = 0.005;

    /// <summary>The tempo points of <paramref name="beats" />, in beat order. Empty for an empty grid.</summary>
    public static List<TempoPoint> Find(IReadOnlyList<BeatMarker> beats)
    {
        var count = beats.Count;
        var points = new List<TempoPoint>();
        if (count == 0) return points;
        var isPoint = new bool[count];
        var rampEnd = new int[count];
        var rampOf = new int[count];
        Mark(beats, count, isPoint, rampEnd, rampOf);
        for (var i = 0; i < count; i++)
        {
            if (isPoint[i])
                points.Add(new TempoPoint(i, beats[i].Bpm, rampEnd[i] >= 0 ? TempoTransition.Progressive : TempoTransition.Constant));
        }

        return points;
    }

    /// <summary>
    ///     Marks the first <paramref name="count" /> beats without allocating: <paramref name="isPoint" /> is true on a tempo
    ///     point, <paramref name="rampEnd" /> holds the last beat of the ramp a beat starts (else -1), and
    ///     <paramref name="rampOf" /> the first beat of the ramp a beat lies strictly inside (else -1). The arrays must
    ///     hold at least <paramref name="count" /> items.
    /// </summary>
    public static void Mark(IReadOnlyList<BeatMarker> beats, int count, bool[] isPoint, int[] rampEnd, int[] rampOf)
    {
        for (var i = 0; i < count; i++)
        {
            isPoint[i] = false;
            rampEnd[i] = -1;
            rampOf[i] = -1;
        }

        var start = 0;
        while (start < count - 1)
        {
            var direction = Direction(beats[start].Bpm, beats[start + 1].Bpm);
            if (direction == 0)
            {
                start++;
                continue;
            }

            var end = start + 1;
            while (end < count - 1 && Direction(beats[end].Bpm, beats[end + 1].Bpm) == direction) end++;
            if (end - start >= 2)
            {
                rampEnd[start] = end;
                isPoint[start] = true;
                isPoint[end] = true;
                for (var k = start + 1; k < end; k++) rampOf[k] = start;
            }

            start = end;
        }

        for (var i = 0; i < count; i++)
        {
            if (i == 0 || rampOf[i] < 0 && Differs(beats[i - 1].Bpm, beats[i].Bpm)) isPoint[i] = true;
        }
    }

    /// <summary>The point on beat <paramref name="beat" />, or null when that beat is not a tempo point.</summary>
    public static TempoPoint? At(IReadOnlyList<TempoPoint> points, int beat)
    {
        foreach (var point in points)
        {
            if (point.Beat == beat) return point;
        }

        return null;
    }

    /// <summary>How the tempo leaves beat <paramref name="beat" />: progressive when it starts a ramp, else constant.</summary>
    public static TempoTransition TransitionAt(IReadOnlyList<BeatMarker> beats, int beat) =>
        At(Find(beats), beat)?.Transition ?? TempoTransition.Constant;

    /// <summary>The last point before beat <paramref name="beat" />, or null.</summary>
    public static TempoPoint? Before(IReadOnlyList<TempoPoint> points, int beat)
    {
        TempoPoint? found = null;
        foreach (var point in points)
        {
            if (point.Beat >= beat) break;
            found = point;
        }

        return found;
    }

    /// <summary>The first point after beat <paramref name="beat" />, or null.</summary>
    public static TempoPoint? After(IReadOnlyList<TempoPoint> points, int beat)
    {
        foreach (var point in points)
        {
            if (point.Beat > beat) return point;
        }

        return null;
    }

    /// <summary>True when <paramref name="a" /> and <paramref name="b" /> are a real tempo change.</summary>
    public static bool Differs(double a, double b) => Math.Abs(a - b) > BpmEpsilon;

    private static int Direction(double a, double b) => !Differs(a, b) ? 0 : b > a ? 1 : -1;
}
