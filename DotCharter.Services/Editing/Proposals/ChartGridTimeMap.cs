namespace DotCharter.Services.Editing.Proposals;

/// <summary>
///     Where a chart time lands after a step that moves the chart WITH the beat grid (a tempo change, an inserted or
///     removed beat or measure). The chart is placed by beat, so a time is read as a beat position on the grid before the
///     step, moved by the beats the step inserted or removed in front of it, and read back as a time on the grid after.
///     The chart steps' rule gate maps the findings the chart already had through it (<see cref="ChartOperationGate" />),
///     so a finding that only moved with its note is not taken for a new one.
/// </summary>
internal static class ChartGridTimeMap
{
    /// <summary>How close to a beat a position counts as on it: a note on the pivot beat moves with the beat.</summary>
    private const double OnBeat = 1e-6;

    /// <summary>
    ///     The map from a time on <paramref name="before" /> to the same chart position on <paramref name="after" />, the
    ///     position moved by <paramref name="shift" /> (beat index in, beat index out). Both grids are copied, so later edits
    ///     to them do not change the map.
    /// </summary>
    public static Func<double, double> Following(IList<BeatMarker> before, IList<BeatMarker> after, Func<double, double> shift)
    {
        List<BeatMarker> from = [.. before.Select(b => b.Clone())];
        var to = after.Select(b => b.Time).ToArray();
        return ms => TimelineMath.TryBeatOffsetFromMs(ms, from, out var beat, out var offset) && to.Length >= 2
            ? TimeAt(to, shift(beat + offset))
            : ms;
    }

    /// <summary>The beat shift of a step that leaves every chart position where it was (a tempo change).</summary>
    public static double Same(double beat) => beat;

    /// <summary>The beat shift that moves every position from beat <paramref name="pivot" /> on by <paramref name="by" /> beats.</summary>
    public static Func<double, double> From(int pivot, int by) => beat => beat >= pivot - OnBeat ? beat + by : beat;

    /// <summary>The time of fractional beat <paramref name="beat" /> on a grid of beat times, extrapolated off its ends
    /// as <see cref="TimelineMath.CalculateTimeMs" /> does.</summary>
    private static double TimeAt(double[] times, double beat)
    {
        var index = (int)Math.Clamp(Math.Floor(beat), 0, times.Length - 2);
        return times[index] + (beat - index) * (times[index + 1] - times[index]);
    }
}
