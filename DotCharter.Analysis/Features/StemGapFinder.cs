namespace DotCharter.Analysis.Features;

/// <summary>A struck chart note for the gap search: when it starts and ends, its pitch, and whether it is played legato (hammer-on, pull-off, tap, slide target).</summary>
public sealed record StemChartNote(double Ms, double EndMs, int Midi, bool Legato);

/// <summary>Why a chart note may have no pluck in the stem.</summary>
public enum StemMissingPluckKind
{
    /// <summary>The note is played legato, so no pluck is expected.</summary>
    Legato,

    /// <summary>The note before it has the same pitch: the stem likely holds one note where the chart re-plucks.</summary>
    SamePitch,

    /// <summary>Nothing explains it.</summary>
    Unexplained
}

/// <summary>
///     A pluck the stem plays with no chart note near it: when, how strong (1 = the stem's 99th percentile), how long until
///     the next onset, the note heard, and the index of a held chart note it falls inside (a likely re-pluck), if any.
/// </summary>
public sealed record StemExtraPluck(double Ms, float Strength, double LengthMs, int? HeardMidi, int? HeldBy);

/// <summary>A chart note (its index in the list searched) with no pluck near it, and the likely reason.</summary>
public sealed record StemMissingPluck(int Note, StemMissingPluckKind Kind);

/// <summary>
///     How the gap search reads: an onset at least <see cref="MinStrength" /> strong is a pluck, and it belongs to a note
///     within <see cref="ToleranceMs" />; a pluck with no note counts when it sounds at least <see cref="MinLengthMs" />
///     (until the next pluck) and has a pitch.
/// </summary>
public sealed record StemGapOptions(double ToleranceMs = StemPlucks.DefaultToleranceMs, float MinStrength = StemPlucks.DefaultMinStrength, double MinLengthMs = 100)
{
    public static StemGapOptions Default { get; } = new();
}

/// <summary>Both halves of a gap search.</summary>
public sealed record StemGaps(IReadOnlyList<StemExtraPluck> Extra, IReadOnlyList<StemMissingPluck> Missing);

/// <summary>
///     The other half of a stem check: plucks the stem plays that the chart has no note for (inside a held note, a likely
///     re-pluck), and chart notes the stem has no pluck for (legato, a likely re-pluck of one held note, or unexplained).
///     Only pitched plucks that sound long enough count as missing notes, so a cut-off tail or a drum hit is not
///     reported. Suggests, never edits. Pure.
/// </summary>
public static class StemGapFinder
{
    /// <summary>Searches the notes and plucks from <paramref name="fromMs" /> to <paramref name="toMs" /> (end exclusive); <paramref name="notes" /> in time order.</summary>
    public static StemGaps Find(StemAnalysis stem, IReadOnlyList<StemChartNote> notes, double fromMs, double toMs, StemGapOptions? options = null,
        StemNoteCheckOptions? check = null)
    {
        ArgumentNullException.ThrowIfNull(stem);
        ArgumentNullException.ThrowIfNull(notes);
        options ??= StemGapOptions.Default;
        var all = stem.Plucks(fromMs - options.ToleranceMs, toMs + options.ToleranceMs, options.MinStrength);
        return new StemGaps(Extra(stem, notes, all, fromMs, toMs, options, check), Missing(notes, all, fromMs, toMs, options));
    }

    private static List<StemExtraPluck> Extra(StemAnalysis stem, IReadOnlyList<StemChartNote> notes, IReadOnlyList<AudioOnset> all, double fromMs, double toMs,
        StemGapOptions options, StemNoteCheckOptions? check)
    {
        var extra = new List<StemExtraPluck>();
        for (var i = 0; i < all.Count; i++)
        {
            var onset = all[i];
            if (onset.TimeMs < fromMs || onset.TimeMs >= toMs) continue;
            if (notes.Any(n => Math.Abs(n.Ms - onset.TimeMs) <= options.ToleranceMs)) continue;
            var length = (i + 1 < all.Count ? all[i + 1].TimeMs : stem.Features.DurationMs) - onset.TimeMs;
            if (length < options.MinLengthMs) continue;
            if (StemNoteCheck.Heard(stem.Pitch, onset.TimeMs, check) is not { } heard) continue;
            extra.Add(new StemExtraPluck(onset.TimeMs, onset.Strength, length, heard, HeldBy(notes, onset.TimeMs)));
        }

        return extra;
    }

    // The latest chart note that started before the pluck and still sounds there.
    private static int? HeldBy(IReadOnlyList<StemChartNote> notes, double ms)
    {
        int? held = null;
        for (var n = 0; n < notes.Count && notes[n].Ms < ms; n++)
        {
            if (notes[n].EndMs > ms) held = n;
        }

        return held;
    }

    private static List<StemMissingPluck> Missing(IReadOnlyList<StemChartNote> notes, IReadOnlyList<AudioOnset> all, double fromMs, double toMs, StemGapOptions options)
    {
        var missing = new List<StemMissingPluck>();
        for (var n = 0; n < notes.Count; n++)
        {
            var note = notes[n];
            if (note.Ms < fromMs || note.Ms >= toMs || StemPlucks.Nearest(all, note.Ms, options.ToleranceMs) is not null) continue;
            var kind = note.Legato ? StemMissingPluckKind.Legato
                : Previous(notes, n) is { } before && notes[before].Midi == note.Midi ? StemMissingPluckKind.SamePitch
                : StemMissingPluckKind.Unexplained;
            missing.Add(new StemMissingPluck(n, kind));
        }

        return missing;
    }

    // The last note struck before note n (a chord's own notes share its time and are skipped).
    private static int? Previous(IReadOnlyList<StemChartNote> notes, int n)
    {
        for (var i = n - 1; i >= 0; i--)
        {
            if (notes[i].Ms < notes[n].Ms) return i;
        }

        return null;
    }
}
