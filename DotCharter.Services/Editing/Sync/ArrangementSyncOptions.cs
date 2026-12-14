namespace DotCharter.Services.Editing.Sync;

/// <summary>The kinds of charting work "Copy edits to another arrangement" can carry over; any combination.</summary>
[Flags]
public enum ArrangementSyncFeatures
{
    None = 0,

    /// <summary>Everything a note or chord carries except its fingering: techniques, sustain, accents and the rest.</summary>
    Techniques = 1,

    /// <summary>Chord fingerings (the chord's grip) and the finger of a single note.</summary>
    Fingerings = 2,

    /// <summary>Hand shapes.</summary>
    HandShapes = 4,

    /// <summary>FHP anchors (fret-hand positions).</summary>
    Anchors = 8,

    All = Techniques | Fingerings | HandShapes | Anchors
}

/// <summary>
///     What a copy of edits carries over and where. Matching still looks at the whole song, so a hand shape or an anchor
///     travels by the same rule as without options; these only decide what is written. A sound counts when it starts in
///     the range, an anchor when it sits in it, and a hand shape only when it lies wholly inside it and every bar of the
///     target it would replace does too, so nothing outside the range changes.
/// </summary>
/// <param name="Features">The kinds of work to copy.</param>
/// <param name="Start">Where the range starts (inclusive); null = the start of the song.</param>
/// <param name="End">Where the range ends (exclusive); null = the end of the song.</param>
public sealed record ArrangementSyncOptions(
    ArrangementSyncFeatures Features = ArrangementSyncFeatures.All,
    FractionalPosition? Start = null,
    FractionalPosition? End = null)
{
    /// <summary>Everything, over the whole song: what the copy always did.</summary>
    public static readonly ArrangementSyncOptions Everything = new();

    /// <summary>True when the options copy <paramref name="feature" />.</summary>
    public bool Copies(ArrangementSyncFeatures feature) => (Features & feature) != 0;

    /// <summary>True when <paramref name="position" /> is inside the range.</summary>
    public bool Covers(FractionalPosition position) =>
        (Start is not { } s || position >= s) && (End is not { } e || position < e);

    /// <summary>True when the span [start, end) lies wholly inside the range.</summary>
    public bool CoversSpan(FractionalPosition start, FractionalPosition end) =>
        Covers(start) && (End is not { } e || end <= e);

    /// <summary>
    ///     The range of measures <paramref name="fromMeasure" /> to <paramref name="toMeasure" /> (1-based, both included;
    ///     either may be left out for the start or the end of the song) as positions on <paramref name="beats" />, or null
    ///     when the measures are not in the song. A bar line starts a measure.
    /// </summary>
    public static (FractionalPosition? Start, FractionalPosition? End)? MeasureRange(
        IList<BeatMarker> beats, int? fromMeasure, int? toMeasure)
    {
        ArgumentNullException.ThrowIfNull(beats);
        if (fromMeasure is null && toMeasure is null) return (null, null);
        var starts = new List<int>();
        for (var i = 0; i < beats.Count; i++)
        {
            if (beats[i].IsMeasure) starts.Add(i);
        }

        var from = fromMeasure ?? 1;
        var to = toMeasure ?? starts.Count;
        if (from < 1 || to < from || to > starts.Count) return null;
        FractionalPosition? start = from == 1 ? null : new FractionalPosition(starts[from - 1]);
        FractionalPosition? end = to < starts.Count ? new FractionalPosition(starts[to]) : null;
        return (start, end);
    }
}
