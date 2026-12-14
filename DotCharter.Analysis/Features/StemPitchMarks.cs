namespace DotCharter.Analysis.Features;

/// <summary>What a stem pitch lane mark says.</summary>
public enum StemPitchMarkKind
{
    /// <summary>The stem plays another pitch (or the octave) at a chart note (red).</summary>
    WrongPitch,

    /// <summary>The chart strikes a note the stem has no pluck for, and nothing like legato explains it (amber).</summary>
    NoPluck,

    /// <summary>The stem plucks a pitched note where the chart has none (violet).</summary>
    ExtraPluck
}

/// <summary>A struck chart note for the lane's marks, in time order: when it starts and ends, its pitch, the notes struck with it, and whether it is played legato.</summary>
public sealed record StemLaneNote(double Ms, double EndMs, int Midi, IReadOnlyCollection<int> Others, bool Legato);

/// <summary>
///     One mark: its kind, where it sits (time and pitch row), the pitch the stem plays there when known, and the index of
///     its chart note in the list checked (-1 for a pluck with no note).
/// </summary>
public sealed record StemPitchMark(StemPitchMarkKind Kind, double Ms, int Midi, int? HeardMidi, int Note);

/// <summary>
///     The stem pitch lane's marks, from the same checks the MCP's <c>check_stem_notes</c> and <c>find_stem_gaps</c> run
///     (<see cref="StemNoteCheck" />, <see cref="StemGapFinder" />) on the same shared <see cref="StemAnalysis" />, so the
///     lane and the tools agree. A note played legato is never marked for a missing pluck. Pure.
/// </summary>
public static class StemPitchMarks
{
    /// <summary>Every mark for <paramref name="notes" /> (in time order) against <paramref name="stem" />, in time order.</summary>
    public static IReadOnlyList<StemPitchMark> Find(StemAnalysis stem, IReadOnlyList<StemLaneNote> notes, StemNoteCheckOptions? check = null,
        StemGapOptions? gaps = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stem);
        ArgumentNullException.ThrowIfNull(notes);
        var marks = new List<StemPitchMark>();
        for (var i = 0; i < notes.Count; i++)
        {
            if ((i & 255) == 0) cancellationToken.ThrowIfCancellationRequested();
            var n = notes[i];
            var reading = StemNoteCheck.Check(stem.Pitch, n.Ms, n.Midi, n.Others, check);
            if (reading.Verdict is StemNoteVerdict.Pitch or StemNoteVerdict.Octave)
                marks.Add(new StemPitchMark(StemPitchMarkKind.WrongPitch, n.Ms, n.Midi, reading.HeardMidi, i));
        }

        var chart = notes.Select(n => new StemChartNote(n.Ms, n.EndMs, n.Midi, n.Legato)).ToList();
        var found = StemGapFinder.Find(stem, chart, 0, stem.Features.DurationMs + 1, gaps, check);
        foreach (var missing in found.Missing)
        {
            if (missing.Kind == StemMissingPluckKind.Legato) continue;
            var n = notes[missing.Note];
            marks.Add(new StemPitchMark(StemPitchMarkKind.NoPluck, n.Ms, n.Midi, null, missing.Note));
        }

        foreach (var extra in found.Extra)
        {
            if (extra.HeardMidi is not { } heard) continue;
            marks.Add(new StemPitchMark(StemPitchMarkKind.ExtraPluck, extra.Ms, heard, heard, -1));
        }

        marks.Sort((a, b) => a.Ms.CompareTo(b.Ms));
        return marks;
    }
}
