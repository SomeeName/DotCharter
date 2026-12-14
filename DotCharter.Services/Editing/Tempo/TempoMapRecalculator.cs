namespace DotCharter.Services.Editing.Tempo;

/// <summary>
/// Pure tempo-map recomputation used while the user is dragging a beat
/// marker. Shared by the editor's beat drag and the MCP moveBeat step so the math
/// can be unit-tested without driving Avalonia pointer events.
/// </summary>
/// <remarks>
/// Anchor model:
/// <list type="bullet">
///   <item>Beat 0 is always treated as an implicit anchor.</item>
///   <item>Any beat with <see cref="BeatMarker.IsAnchor"/> true is preserved
///         in time and re-priced (BPM is recomputed from the spacing to the
///         next anchor).</item>
///   <item>Only the beats between the dragged beat's previous and next
///         anchor move (<see cref="MovedRange"/>). Each side of the dragged
///         beat is stretched or squeezed as a whole (<see cref="ScaleStretch"/>):
///         every interval and every tempo in it changes by the same factor, so
///         tempo steps and ramps keep their shape. Every other beat
///         keeps its exact time.</item>
///   <item>With no anchor after the dragged beat, the beats after it slide by
///         the same amount and keep their own spacing and tempos.</item>
/// </list>
/// Drag of beat 0 is special-cased: the entire timeline shifts by the
/// time delta with no anchor or tempo changes.
/// </remarks>
public static class TempoMapRecalculator
{
    /// <summary>Lower bound on segment duration to avoid divide-by-zero / huge BPMs.</summary>
    public const double MinSegmentDurationMs = 10.0;

    /// <summary>
    /// Recompute the tempo map after a beat marker has been dragged to
    /// <paramref name="newTime"/>. Mutates <paramref name="beats"/> in place.
    /// <paramref name="originalBeats"/> must be a snapshot taken at drag-start
    /// so anchor flags / pre-drag tempos can be restored before re-pricing.
    /// </summary>
    public static void Recalculate(
        IList<BeatMarker> beats,
        IReadOnlyList<BeatMarker> originalBeats,
        int dragIndex,
        double newTime)
    {
        if (beats.Count == 0) return;
        if (originalBeats.Count != beats.Count)
        {
            // ReSharper disable once LocalizableElement -- developer-facing exception message
            throw new ArgumentException(
                $"originalBeats length ({originalBeats.Count}) must match beats length ({beats.Count}).",
                nameof(originalBeats));
        }

        if (dragIndex < 0 || dragIndex >= beats.Count)
            throw new ArgumentOutOfRangeException(nameof(dragIndex));

        // Restore the pre-drag state so re-pricing always starts from the
        // same baseline, regardless of how many times we've been called
        // during the drag.
        for (var i = 0; i < beats.Count; i++)
        {
            beats[i].IsAnchor = originalBeats[i].IsAnchor;
            beats[i].Time = originalBeats[i].Time;
            beats[i].Bpm = originalBeats[i].Bpm;
        }

        // Beat 0 drag = whole-song shift. No anchor changes; everyone moves
        // by the same delta so tempo and structure are preserved.
        if (dragIndex == 0)
        {
            var delta = newTime - originalBeats[0].Time;
            for (var i = 0; i < beats.Count; i++) beats[i].Time += delta;
            return;
        }

        // Only the beats between the previous and the next anchor move.
        // Every other segment keeps its exact times, even when the saved tempos
        // do not match the spacing or the beats in a bar are not even.
        var previous = PreviousAnchor(originalBeats, dragIndex);
        var next = NextAnchor(originalBeats, dragIndex);

        beats[dragIndex].Time = newTime;
        beats[dragIndex].IsAnchor = true;
        Reprice(beats, originalBeats, previous, dragIndex);

        if (next >= 0)
        {
            Reprice(beats, originalBeats, dragIndex, next);
            return;
        }

        // No anchor after the dragged beat: the rest of the song slides with it
        // and keeps its own spacing and tempos.
        var shift = newTime - originalBeats[dragIndex].Time;
        beats[dragIndex].Bpm = originalBeats[dragIndex].Bpm;
        for (var i = dragIndex + 1; i < beats.Count; i++)
            beats[i].Time = originalBeats[i].Time + shift;
    }

    // Stretches the beats between two fixed beats to their new span, keeping their shape. A stretch squeezed below the
    // shortest span, or one that had no length, falls back to an even spread.
    private static void Reprice(IList<BeatMarker> beats, IReadOnlyList<BeatMarker> originalBeats, int startIdx, int endIdx)
    {
        if (!ScaleStretch(beats, startIdx, endIdx, originalBeats[startIdx].Time, originalBeats[endIdx].Time))
            RepriceSegment(beats, startIdx, endIdx);
    }

    /// <summary>
    /// Stretches or squeezes beats <paramref name="start"/>..<paramref name="end"/> as a whole after one or both ends
    /// moved: <paramref name="oldStart"/> and <paramref name="oldEnd"/> are where the two ends were, and every beat in
    /// between must still be at its old time. Each beat keeps its share of the stretch and each tempo from
    /// <paramref name="start"/> up to <paramref name="end"/> changes by the same factor, so tempo steps and ramps keep
    /// their shape and the two ends stay where they are. False, with nothing changed, when the stretch had no length or
    /// would be shorter than <see cref="MinSegmentDurationMs"/>. The beat drag and the tempo lane share it.
    /// </summary>
    public static bool ScaleStretch(IList<BeatMarker> beats, int start, int end, double oldStart, double oldEnd)
    {
        var oldSpan = oldEnd - oldStart;
        var newSpan = beats[end].Time - beats[start].Time;
        if (end <= start || oldSpan <= 0 || newSpan < MinSegmentDurationMs) return false;

        var scale = newSpan / oldSpan;
        for (var i = start + 1; i < end; i++) beats[i].Time = beats[start].Time + (beats[i].Time - oldStart) * scale;
        for (var i = start; i < end; i++) beats[i].Bpm /= scale;
        return true;
    }

    // Spreads the beats between two fixed beats evenly (in quarter-note units) and
    // gives them the tempo that fits.
    private static void RepriceSegment(IList<BeatMarker> beats, int startIdx, int endIdx)
    {
        var timeSpan = beats[endIdx].Time - beats[startIdx].Time;
        if (timeSpan < MinSegmentDurationMs) timeSpan = MinSegmentDurationMs;

        var segmentUnits = 0.0;
        for (var i = startIdx; i < endIdx; i++)
            segmentUnits += GetQuarterNoteUnits(beats[i]);
        if (segmentUnits <= 0.0) segmentUnits = 1.0;

        var bpm = segmentUnits * 60000.0 / timeSpan;
        beats[startIdx].Bpm = bpm;
        for (var i = startIdx + 1; i < endIdx; i++)
        {
            beats[i].Time = beats[i - 1].Time + GetIntervalMs(beats[i - 1], bpm);
            beats[i].Bpm = bpm;
        }
    }

    /// <summary>
    /// The beats a drag of <paramref name="dragIndex"/> may move: from just after the
    /// previous anchor (or beat 0) to just before the next anchor, or to the last beat
    /// when there is no anchor after it. Dragging beat 0 moves every beat.
    /// </summary>
    public static (int First, int Last) MovedRange(IReadOnlyList<BeatMarker> originalBeats, int dragIndex)
    {
        if (dragIndex < 0 || dragIndex >= originalBeats.Count)
            throw new ArgumentOutOfRangeException(nameof(dragIndex));
        if (dragIndex == 0) return (0, originalBeats.Count - 1);

        var previous = PreviousAnchor(originalBeats, dragIndex);
        var next = NextAnchor(originalBeats, dragIndex);
        return (previous + 1, next < 0 ? originalBeats.Count - 1 : next - 1);
    }

    private static int PreviousAnchor(IReadOnlyList<BeatMarker> beats, int index)
    {
        for (var i = index - 1; i > 0; i--)
        {
            if (beats[i].IsAnchor) return i;
        }

        return 0;
    }

    private static int NextAnchor(IReadOnlyList<BeatMarker> beats, int index)
    {
        for (var i = index + 1; i < beats.Count; i++)
        {
            if (beats[i].IsAnchor) return i;
        }

        return -1;
    }

    private static double GetQuarterNoteUnits(BeatMarker beat)
    {
        var denominator = beat.NoteDenominator > 0 ? beat.NoteDenominator : 4;
        return 4.0 / denominator;
    }

    private static double GetIntervalMs(BeatMarker beat, double bpm) => 60000.0 / bpm * GetQuarterNoteUnits(beat);

    /// <summary>
    /// Convenience: take a defensive copy of the beats so callers can keep
    /// a mutation-safe baseline.
    /// </summary>
    public static List<BeatMarker> Snapshot(IReadOnlyList<BeatMarker> beats)
    {
        var copy = new List<BeatMarker>(beats.Count);
        foreach (var b in beats) copy.Add(b.Clone());

        return copy;
    }
}
