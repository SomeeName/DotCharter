namespace DotCharter.Services.Editing.Tempo;

/// <summary>
///     Changes one tempo point (<see cref="TempoPoints" />): its tempo, whether it holds or glides into the next point,
///     and whether the beats after it keep their times. Shared by the timeline's tempo lane (drag a dot), the Beat dialog
///     and the MCP setBeat step, so all three make the same edit. Pure: it works on the beats it is given.
///     <para>
///         The tempo written on a point runs to the next point: constant, or gliding linear over the music into the next
///         point's tempo (the per-beat ramp of <see cref="TempoRampEdit" />). When the point before is progressive, its
///         glide now ends on the new tempo too.
///     </para>
///     <para>
///         <b>Anchors never move</b>, as in the beat drag (<see cref="TempoMapRecalculator" />): when an anchor lies in
///         the stretch the edit changes, the beats up to it are spread to fit (their tempos scaled), and nothing from the
///         anchor on moves. Otherwise the beats after the stretch slide with its end, keeping their own spacing, up to the
///         next anchor, where they are fitted in the same way.
///     </para>
///     <para>
///         <b>Keep later beats in place</b> holds the next point (and so every beat after it): the stretch has a fixed
///         length, so the point keeps the tempo asked for and the tempo glides to whatever end makes the beats fit. A
///         constant segment whose length does not match the new tempo therefore becomes a glide.
///     </para>
/// </summary>
public static class TempoLaneEdit
{
    private const double MinIntervalMs = TempoMapRecalculator.MinSegmentDurationMs;

    /// <summary>
    ///     Writes tempo <paramref name="bpm" /> and <paramref name="transition" /> on beat <paramref name="beat" />, which
    ///     becomes a tempo point if it was not one. False, with nothing changed, when the beat or the tempo is out of range,
    ///     or the edit would squeeze beats closer than 10 ms or past an anchor.
    /// </summary>
    public static bool SetTempo(IList<BeatMarker> beats, int beat, double bpm, TempoTransition transition, bool keepLaterBeats)
    {
        if (beat < 0 || beat >= beats.Count) return false;
        if (!double.IsFinite(bpm) || bpm < TempoRampEdit.MinBpm || bpm > TempoRampEdit.MaxBpm) return false;

        var before = Copy(beats);
        var points = TempoPoints.Find(Read(beats));
        if (Write(beats, points, beat, bpm, transition, keepLaterBeats) && Valid(beats)) return true;
        Restore(beats, before);
        return false;
    }

    /// <summary>
    ///     Removes the tempo point on beat <paramref name="beat" />: its stretch takes the tempo of the beat before it, and
    ///     the point before it runs on to the next point the way it did. False for beat 0, a beat that is not a point, or an
    ///     edit that does not fit.
    /// </summary>
    public static bool DeletePoint(IList<BeatMarker> beats, int beat, bool keepLaterBeats)
    {
        if (beat <= 0 || beat >= beats.Count) return false;
        var points = TempoPoints.Find(Read(beats));
        if (TempoPoints.At(points, beat) is null || TempoPoints.Before(points, beat) is not { } previous) return false;

        var before = Copy(beats);
        var end = TempoPoints.After(points, beat)?.Beat ?? beats.Count;
        var held = beats[beat - 1].Bpm;
        for (var i = beat; i < end; i++) beats[i].Bpm = held;
        points.RemoveAll(p => p.Beat == beat);
        if (Write(beats, points, previous.Beat, previous.Bpm, previous.Transition, keepLaterBeats) && Valid(beats)) return true;
        Restore(beats, before);
        return false;
    }

    // `points` are the map's points before the edit: the edit's own writes must not move the stretch it works on.
    private static bool Write(IList<BeatMarker> beats, List<TempoPoint> points, int beat, double bpm, TempoTransition transition,
        bool keepLaterBeats)
    {
        var previous = TempoPoints.Before(points, beat);
        var next = TempoPoints.After(points, beat);
        var rampIn = previous is { Transition: TempoTransition.Progressive };
        var start = rampIn ? previous!.Value.Beat : beat;
        var end = next?.Beat ?? beats.Count - 1;
        var oldEnd = beats[end].Time;
        var anchor = FirstAnchor(beats, start, end);
        var oldTempos = beats.Select(b => b.Bpm).ToArray();

        if (rampIn) Glide(beats, start, beat, beats[start].Bpm, bpm);
        if (transition == TempoTransition.Progressive && next is { } to) Glide(beats, beat, end, bpm, to.Bpm);
        else Hold(beats, beat, next is null ? beats.Count : end, bpm);

        if (anchor >= 0)
        {
            // An anchor inside the stretch ends the edit there, as it ends a beat drag: the beats up to it are fitted
            // to it, and the anchor and every beat after it keep their times and tempos.
            for (var i = anchor; i < beats.Count; i++) beats[i].Bpm = oldTempos[i];
            return FitTo(beats, start, anchor);
        }

        if (keepLaterBeats && next is not null) return FitHoldingStart(beats, start, beat, end, bpm, transition);

        Retime(beats, start, end);
        return next is null || SlideAfter(beats, end, oldEnd);
    }

    // The beats after the stretch's end slide with it, keeping their own spacing, until the next anchor; before that
    // anchor they are spread to fit, their tempos scaled, so the anchor stays where it is.
    private static bool SlideAfter(IList<BeatMarker> beats, int end, double oldEnd)
    {
        var shift = beats[end].Time - oldEnd;
        if (Math.Abs(shift) < 1e-9) return true;

        var anchor = FirstAnchor(beats, end, beats.Count - 1);
        if (anchor < 0)
        {
            for (var i = end + 1; i < beats.Count; i++) beats[i].Time += shift;
            return true;
        }

        if (beats[anchor].Time - beats[end].Time < MinIntervalMs * (anchor - end)) return false;
        return TempoMapRecalculator.ScaleStretch(beats, end, anchor, oldEnd, beats[anchor].Time);
    }

    // Keep later beats in place: the next point is fixed, so the stretch's length is too. A glide into the edited
    // point is re-timed first; then the edited point keeps its tempo and the glide out of it ends on the tempo that
    // makes its beats land exactly on the next point.
    private static bool FitHoldingStart(IList<BeatMarker> beats, int start, int beat, int end, double bpm, TempoTransition transition)
    {
        Retime(beats, start, beat);
        var length = beats[end].Time - beats[beat].Time;
        if (length < MinIntervalMs * (end - beat)) return false;
        if (end - beat == 1) return Math.Abs(Interval(beats[beat], bpm) - length) < 0.001 || FitTo(beats, beat, end);

        // A constant tempo that already fits stays constant.
        if (transition == TempoTransition.Constant && Math.Abs(GlideLength(beats, beat, end, bpm, bpm) - length) < 0.001)
        {
            Hold(beats, beat, end, bpm);
            Retime(beats, beat, end);
            return true;
        }

        double low = TempoRampEdit.MinBpm, high = TempoRampEdit.MaxBpm;
        if (GlideLength(beats, beat, end, bpm, low) < length || GlideLength(beats, beat, end, bpm, high) > length) return false;
        for (var i = 0; i < 80; i++)
        {
            var mid = (low + high) / 2;
            if (GlideLength(beats, beat, end, bpm, mid) > length) low = mid;
            else high = mid;
        }

        var fixedEnd = beats[end].Time;
        Glide(beats, beat, end, bpm, (low + high) / 2);
        Retime(beats, beat, end);
        beats[end].Time = fixedEnd;
        return true;
    }

    // Writes a glide linear over the music from `from` on beat `start` towards `to` on beat `end` (exclusive).
    private static void Glide(IList<BeatMarker> beats, int start, int end, double from, double to)
    {
        var length = Quarters(beats, start, end);
        var at = 0.0;
        for (var i = start; i < end; i++)
        {
            beats[i].Bpm = from + (to - from) * (at / length);
            at += Quarters(beats[i]);
        }
    }

    private static double GlideLength(IList<BeatMarker> beats, int start, int end, double from, double to)
    {
        var length = Quarters(beats, start, end);
        var at = 0.0;
        var total = 0.0;
        for (var i = start; i < end; i++)
        {
            total += Interval(beats[i], from + (to - from) * (at / length));
            at += Quarters(beats[i]);
        }

        return total;
    }

    private static void Hold(IList<BeatMarker> beats, int start, int end, double bpm)
    {
        for (var i = start; i < end && i < beats.Count; i++) beats[i].Bpm = bpm;
    }

    // Places beats start+1..end from the tempos written on the beats before them.
    private static void Retime(IList<BeatMarker> beats, int start, int end)
    {
        for (var i = start + 1; i <= end; i++) beats[i].Time = beats[i - 1].Time + Interval(beats[i - 1], beats[i - 1].Bpm);
    }

    // Spreads beats start..end so beat `end` keeps its time (it is the fixed beat), by
    // scaling every interval in between by one factor; the tempos are scaled to match, so the map stays consistent.
    private static bool FitTo(IList<BeatMarker> beats, int start, int end)
    {
        var target = beats[end].Time;
        var natural = 0.0;
        for (var i = start; i < end; i++) natural += Interval(beats[i], beats[i].Bpm);
        var span = target - beats[start].Time;
        if (natural <= 0 || span < MinIntervalMs * (end - start)) return false;

        var scale = span / natural;
        for (var i = start; i < end; i++) beats[i].Bpm /= scale;
        for (var i = start + 1; i < end; i++) beats[i].Time = beats[i - 1].Time + Interval(beats[i - 1], beats[i - 1].Bpm);
        return true;
    }

    // The first anchor after `start`, up to and including `end`; -1 when there is none.
    private static int FirstAnchor(IList<BeatMarker> beats, int start, int end)
    {
        for (var i = start + 1; i <= end && i < beats.Count; i++)
        {
            if (beats[i].IsAnchor) return i;
        }

        return -1;
    }

    private static bool Valid(IList<BeatMarker> beats)
    {
        for (var i = 1; i < beats.Count; i++)
        {
            if (!double.IsFinite(beats[i].Time) || beats[i].Time - beats[i - 1].Time < MinIntervalMs - 1e-6) return false;
        }

        return true;
    }

    private static double Interval(BeatMarker beat, double bpm) => 60000.0 / bpm * Quarters(beat);

    private static double Quarters(BeatMarker beat) => 4.0 / (beat.NoteDenominator > 0 ? beat.NoteDenominator : 4);

    private static double Quarters(IList<BeatMarker> beats, int start, int end)
    {
        var total = 0.0;
        for (var i = start; i < end; i++) total += Quarters(beats[i]);
        return total > 0 ? total : 1;
    }

    private static IReadOnlyList<BeatMarker> Read(IList<BeatMarker> beats) => beats as IReadOnlyList<BeatMarker> ?? [.. beats];

    private static (double Time, double Bpm)[] Copy(IList<BeatMarker> beats) => [.. beats.Select(b => (b.Time, b.Bpm))];

    private static void Restore(IList<BeatMarker> beats, (double Time, double Bpm)[] saved)
    {
        for (var i = 0; i < beats.Count; i++) (beats[i].Time, beats[i].Bpm) = saved[i];
    }
}
