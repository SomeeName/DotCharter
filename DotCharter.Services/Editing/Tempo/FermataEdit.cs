namespace DotCharter.Services.Editing.Tempo;

/// <summary>How a <see cref="FermataEdit" /> ended.</summary>
public enum FermataEditResult
{
    Applied,

    /// <summary>The beat is not on the grid, or it is the last beat (it has no length to hold).</summary>
    NoSuchBeat,

    /// <summary>The extra time is not a positive number of milliseconds, or longer than <see cref="FermataEdit.MaxExtraMs" />.</summary>
    BadLength,

    /// <summary>"Keep later beats in place" found no anchor or bar line after the next beat to hold.</summary>
    NothingToHold,

    /// <summary>"Keep later beats in place" would squeeze the beats up to the held one below the shortest beat.</summary>
    NoRoom
}

/// <summary>
///     Beat ▸ Fermata…: holds one beat longer, the way a Guitar Pro fermata imports (<c>GpBeatMapBuilder</c>). The beat is
///     marked (<see cref="BeatMarker.HasFermata" />), so the beat strip shows the sign. By default every later beat moves by
///     the extra time, keeping its own spacing. With <c>keepLaterBeatsInPlace</c> the beats from the next anchor (or, with
///     no anchor, the next bar line) on stay where they are, and only the beats in between are spread evenly over what is
///     left, as a beat drag moves only the beats between two anchors (<see cref="TempoMapRecalculator" />). The held beat
///     and the one after it become anchors, so a later drag keeps the hold. Notes sit on the beats by musical position, so
///     they follow.
/// </summary>
public static class FermataEdit
{
    /// <summary>The longest extra time a fermata takes, one minute.</summary>
    public const double MaxExtraMs = 60000;

    /// <summary>The extra time a <paramref name="factor" /> gives beat <paramref name="index" /> (2 = twice as long: one beat more).</summary>
    public static double ExtraMsForFactor(IList<BeatMarker> beats, int index, double factor) =>
        index >= 0 && index + 1 < beats.Count ? (factor - 1) * (beats[index + 1].Time - beats[index].Time) : double.NaN;

    /// <summary>Holds beat <paramref name="index" /> <paramref name="extraMs" /> longer. Changes nothing unless it returns
    ///     <see cref="FermataEditResult.Applied" />.</summary>
    public static FermataEditResult Apply(IList<BeatMarker> beats, int index, double extraMs, bool keepLaterBeatsInPlace)
    {
        if (index < 0 || index + 1 >= beats.Count) return FermataEditResult.NoSuchBeat;
        if (!double.IsFinite(extraMs) || extraMs <= 0 || extraMs > MaxExtraMs) return FermataEditResult.BadLength;

        var next = index + 1;
        if (keepLaterBeatsInPlace)
        {
            var hold = HeldBeat(beats, next);
            if (hold < 0) return FermataEditResult.NothingToHold;
            var nextAt = beats[next].Time + extraMs;
            if (beats[hold].Time - nextAt < TempoMapRecalculator.MinSegmentDurationMs * (hold - next)) return FermataEditResult.NoRoom;
            beats[next].Time = nextAt;
            Spread(beats, next, hold);
        }
        else
        {
            for (var i = next; i < beats.Count; i++) beats[i].Time += extraMs;
        }

        var beat = beats[index];
        beat.Bpm = 60000.0 * Quarters(beat) / (beats[next].Time - beat.Time);
        beat.HasFermata = true;
        beat.IsAnchor = true;
        beats[next].IsAnchor = true;
        return FermataEditResult.Applied;
    }

    /// <summary>The first anchor after <paramref name="next" />, else the first bar line after it; -1 when there is neither.</summary>
    private static int HeldBeat(IList<BeatMarker> beats, int next)
    {
        for (var i = next + 1; i < beats.Count; i++)
        {
            if (beats[i].IsAnchor) return i;
        }

        for (var i = next + 1; i < beats.Count; i++)
        {
            if (beats[i].IsMeasure) return i;
        }

        return -1;
    }

    /// <summary>Spaces the beats between <paramref name="from" /> and <paramref name="to" /> evenly in quarter notes and
    ///     gives them the tempo that fits.</summary>
    private static void Spread(IList<BeatMarker> beats, int from, int to)
    {
        var quarters = 0.0;
        for (var i = from; i < to; i++) quarters += Quarters(beats[i]);
        var msPerQuarter = (beats[to].Time - beats[from].Time) / quarters;
        for (var i = from; i < to; i++)
        {
            beats[i].Bpm = 60000.0 / msPerQuarter;
            if (i > from) beats[i].Time = beats[i - 1].Time + msPerQuarter * Quarters(beats[i - 1]);
        }
    }

    private static double Quarters(BeatMarker beat) => 4.0 / (beat.NoteDenominator > 0 ? beat.NoteDenominator : 4);
}
