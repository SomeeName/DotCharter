namespace DotCharter.Analysis.Features;

/// <summary>Whether a note's pluck sits on it, the note alone is off, or its whole measure is off (the beat map).</summary>
public enum StemTimingKind
{
    /// <summary>The pluck is within the threshold of the note.</summary>
    Ok,

    /// <summary>The note alone is off: its pluck is beyond the threshold from the note (or from its measure's shared offset).</summary>
    Note,

    /// <summary>The note is off together with its measure: the beat map is off there, not the note.</summary>
    Bar
}

/// <summary>A note with a pluck: its time, the measure it is in, and the pluck's offset (pluck minus note, ms).</summary>
public sealed record StemTimedNote(double Ms, int Measure, double OffsetMs);

/// <summary>A measure whose notes share one offset beyond the threshold: how many notes it has and their median offset.</summary>
public sealed record StemMeasureOffset(int Measure, int Notes, double MedianOffsetMs);

/// <summary>How many plucks a stretch has, how many sit early or late beyond the threshold, and their median offset.</summary>
public sealed record StemTimingSummary(int Plucks, int Early, int Late, double MedianOffsetMs);

/// <summary>The verdict for each note (same order as given) and the measures that are off as a whole.</summary>
public sealed record StemTiming(IReadOnlyList<StemTimingKind> Kinds, IReadOnlyList<StemMeasureOffset> Measures);

/// <summary>
///     Note timing against the stem's plucks: tells a beat map that is off in a measure (most of its notes share one
///     offset beyond the threshold) from single notes that are off. Pure.
/// </summary>
public static class StemTimingCheck
{
    /// <summary>How far a pluck may sit from its note before the note counts as off, by default.</summary>
    public const double DefaultThresholdMs = 20;

    /// <summary>
    ///     Classifies each note. A measure is off as a whole when it has at least two plucks, their median offset is beyond
    ///     <paramref name="thresholdMs" /> and at least two thirds of them lie within the threshold of that median. In such a
    ///     measure a note is <see cref="StemTimingKind.Note" /> only when it is off from the shared offset too.
    /// </summary>
    public static StemTiming Classify(IReadOnlyList<StemTimedNote> notes, double thresholdMs = DefaultThresholdMs)
    {
        ArgumentNullException.ThrowIfNull(notes);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(thresholdMs);
        var shifted = new Dictionary<int, double>();
        var measures = new List<StemMeasureOffset>();
        foreach (var group in notes.GroupBy(n => n.Measure).OrderBy(g => g.Key))
        {
            var offsets = group.Select(n => n.OffsetMs).ToList();
            if (offsets.Count < 2) continue;
            var median = Median(offsets);
            if (Math.Abs(median) <= thresholdMs) continue;
            var agree = offsets.Count(o => Math.Abs(o - median) <= thresholdMs);
            if (agree * 3 < offsets.Count * 2) continue;
            shifted[group.Key] = median;
            measures.Add(new StemMeasureOffset(group.Key, offsets.Count, median));
        }

        var kinds = notes.Select(n => shifted.TryGetValue(n.Measure, out var shared)
            ? Math.Abs(n.OffsetMs - shared) > thresholdMs ? StemTimingKind.Note : StemTimingKind.Bar
            : Math.Abs(n.OffsetMs) > thresholdMs ? StemTimingKind.Note : StemTimingKind.Ok).ToList();
        return new StemTiming(kinds, measures);
    }

    /// <summary>The early and late count and the median of some pluck offsets.</summary>
    public static StemTimingSummary Summarize(IReadOnlyCollection<double> offsets, double thresholdMs = DefaultThresholdMs) =>
        new(offsets.Count, offsets.Count(o => o < -thresholdMs), offsets.Count(o => o > thresholdMs), offsets.Count == 0 ? 0 : Median([.. offsets]));

    /// <summary>The median of <paramref name="values" /> (sorts the list).</summary>
    public static double Median(List<double> values)
    {
        values.Sort();
        var mid = values.Count / 2;
        return values.Count % 2 == 1 ? values[mid] : (values[mid - 1] + values[mid]) / 2;
    }
}
