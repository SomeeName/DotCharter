using DotCharter.Core.Linking;

namespace DotCharter.Services.Editing.Tempo;

/// <summary>
///     Tempo map ▸ Tempo ramp (accelerando / ritardando): the tempo moves in a straight line over the music, not
///     over the clock, from the tempo on the start beat to the target on the end beat, and each beat inside takes the
///     tempo where it starts. That is the same glide a Guitar Pro linear tempo automation imports as
///     (<c>GpBeatMapBuilder</c>), so an imported ramp and a hand-made one look the same. Only the beats inside the range
///     move; the end beat and everything after it then go through <see cref="ITempoService.UpdateBpm" />, the edit the Beat
///     dialog makes, so the beats after the range keep their musical spacing at the target tempo. Notes sit on the beats
///     by musical position, so they follow.
/// </summary>
public static class TempoRampEdit
{
    /// <summary>The slowest and fastest tempo the ramp accepts, the Beat dialog's range.</summary>
    public const double MinBpm = 1;

    /// <inheritdoc cref="MinBpm" />
    public const double MaxBpm = 999;

    /// <summary>
    ///     Writes the ramp from beat <paramref name="startBeat" /> to beat <paramref name="endBeat" /> into
    ///     <paramref name="beats" />. It starts at <paramref name="startBpm" /> when one is given ("M10 at 80 to M20 at
    ///     120" in one edit), otherwise at the tempo already on the start beat. False, with nothing changed, when the range
    ///     is empty, out of the grid, or either tempo is out of range.
    /// </summary>
    public static bool Apply(IList<BeatMarker> beats, int startBeat, int endBeat, double targetBpm, ITempoService tempo,
        double? startBpm = null)
    {
        ArgumentNullException.ThrowIfNull(tempo);
        if (startBeat < 0 || endBeat >= beats.Count || endBeat <= startBeat) return false;
        if (!InRange(targetBpm)) return false;
        if (startBpm is { } given && !InRange(given)) return false;

        var fromBpm = startBpm ?? (beats[startBeat].Bpm > 0 ? beats[startBeat].Bpm : targetBpm);
        var length = QuartersBetween(beats, startBeat, endBeat);
        var at = 0.0;
        for (var i = startBeat; i < endBeat; i++)
        {
            var beat = beats[i];
            beat.Bpm = fromBpm + (targetBpm - fromBpm) * (at / length);
            at += Quarters(beat);

            // The ramp decides where every beat after the start sits, an anchored one included.
            var next = beats[i + 1];
            next.IsAnchor = false;
            next.Time = beat.Time + 60000.0 / beat.Bpm * Quarters(beat);
        }

        tempo.UpdateBpm(beats, endBeat, targetBpm);
        return true;
    }

    /// <summary>
    ///     The beat that is beat <paramref name="beat" /> (1-based) of measure <paramref name="measure" /> (1-based, the
    ///     numbers the timeline prints); -1 when the grid has no such beat.
    /// </summary>
    public static int BeatIndexOf(IList<BeatMarker> beats, int measure, int beat)
    {
        var measures = MeasureGrid.Build(beats);
        if (measure < 1 || measure > measures.Count) return -1;
        var span = measures[measure - 1];
        return beat >= 1 && beat <= span.BeatCount ? span.StartBeat + beat - 1 : -1;
    }

    /// <summary>The measure and beat (both 1-based) of beat <paramref name="index" />; null before the first bar line.</summary>
    public static (int Measure, int Beat)? MeasureAndBeatOf(IList<BeatMarker> beats, int index)
    {
        var measures = MeasureGrid.Build(beats);
        for (var m = 0; m < measures.Count; m++)
        {
            if (index >= measures[m].StartBeat && index < measures[m].EndBeat) return (m + 1, index - measures[m].StartBeat + 1);
        }

        return null;
    }

    /// <summary>
    ///     The beats a ramp over <paramref name="startMs" />..<paramref name="endMs" /> runs between: the beat at or before
    ///     the start and the beat at or after the end. A point (nothing selected: the playhead) runs from
    ///     the bar line at or before it to the next bar line. Null on a grid with fewer than two beats.
    /// </summary>
    public static (int Start, int End)? RangeAround(IList<BeatMarker> beats, double startMs, double endMs)
    {
        if (beats.Count < 2) return null;
        const double tolerance = 0.5;
        var start = 0;
        for (var i = 0; i < beats.Count && beats[i].Time <= startMs + tolerance; i++) start = i;
        var end = beats.Count - 1;
        for (var i = beats.Count - 1; i >= 0 && beats[i].Time >= endMs - tolerance; i--) end = i;
        if (endMs - startMs > tolerance && end > start) return (start, end);

        while (start > 0 && !beats[start].IsMeasure) start--;
        end = start + 1;
        while (end < beats.Count - 1 && !beats[end].IsMeasure) end++;
        return (start, end);
    }

    /// <summary>True for a tempo the ramp accepts: finite and within <see cref="MinBpm" />..<see cref="MaxBpm" />.</summary>
    public static bool InRange(double bpm) => double.IsFinite(bpm) && bpm is >= MinBpm and <= MaxBpm;

    private static double Quarters(BeatMarker beat) => 4.0 / (beat.NoteDenominator > 0 ? beat.NoteDenominator : 4);

    private static double QuartersBetween(IList<BeatMarker> beats, int start, int end)
    {
        var total = 0.0;
        for (var i = start; i < end; i++) total += Quarters(beats[i]);
        return total;
    }
}
