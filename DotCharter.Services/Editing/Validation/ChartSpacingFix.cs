using DotCharter.Core.Linking;
using DotCharter.Services.Editing.HandShapes;
using DotCharter.Services.State;

namespace DotCharter.Services.Editing.Validation;

/// <summary>
///     The spacing questions shared by <c>SustainSpacingRule</c> (D90/D91), <c>HandShapeGapRule</c> (D15)
///     and their one-click fixes, so a finding and its fix cannot disagree.
///     <para>
///         The NEXT SOUND after a note or chord is the next position, on any string, where a note or
///         chord of the same level starts: the one <c>ChartSpacingEnforcer</c> spaces sustains against.
///         The gap is the user's minimum note distance setting (<see cref="SpacingGap" />). A fix
///         trims to the setting its finding names (<see cref="MinNoteDistanceText.GapOf" />), so the
///         warning and its fix always agree. A sound that starts less than one gap before the next
///         sound has no room for a sustain that leaves it (a fast strum keeps its short strike
///         sustain), so it is never reported. A trim that would leave a sustain under 5 ms removes
///         it instead, so a fix never trades one finding for a D91.
///     </para>
///     <para>
///         Every fix is one undo step, computed on the live level, and offered only where it is
///         unambiguous: a slide, an unpitched slide or a bend point past the new end needs a charter's
///         choice, and a hand shape that cannot end before its last chord keeps its end.
///     </para>
/// </summary>
public static class ChartSpacingFix
{
    /// <summary>A sustain under this many milliseconds is a leftover (D91).</summary>
    public const double MinSustainMs = 5.0;

    /// <summary>Every distinct note and chord position of <paramref name="level" />, sorted.</summary>
    internal static FractionalPosition[] SoundPositions(ChartLevel level) =>
        [.. level.Notes.Select(n => n.Position).Concat(level.Chords.Select(c => c.Position)).Distinct().Order()];

    /// <summary>The first position in <paramref name="sorted" /> after <paramref name="position" />, or null.</summary>
    internal static FractionalPosition? After(FractionalPosition[] sorted, FractionalPosition position)
    {
        int lo = 0, hi = sorted.Length;
        while (lo < hi)
        {
            var mid = (lo + hi) >> 1;
            if (sorted[mid] <= position) lo = mid + 1;
            else hi = mid;
        }

        return lo < sorted.Length ? sorted[lo] : null;
    }

    /// <summary>
    ///     The longest sustain a sound at <paramref name="position" /> may keep and still leave the gap
    ///     <paramref name="spacing" /> before <paramref name="next" />, or null when there is no room for any.
    /// </summary>
    internal static FractionalPosition? LongestSustain(FractionalPosition position, FractionalPosition next,
        IList<BeatMarker> beats, SpacingGap spacing)
    {
        var longest = next - position - spacing.At(position, beats);
        return longest > FractionalPosition.Zero ? longest : null;
    }

    /// <summary>Whether a sustain shorter than <see cref="MinSustainMs" /> (but not zero).</summary>
    internal static bool IsUnderFiveMs(FractionalPosition position, FractionalPosition sustain, IList<BeatMarker> beats) =>
        sustain > FractionalPosition.Zero &&
        (position + sustain).GetPositionMs(beats) - position.GetPositionMs(beats) < MinSustainMs;

    /// <summary>
    ///     <paramref name="length" />, or zero when that is a sustain under 5 ms: what a trim leaves,
    ///     so it never leaves a D91 behind.
    /// </summary>
    private static FractionalPosition Kept(FractionalPosition position, FractionalPosition length, IList<BeatMarker> beats) =>
        IsUnderFiveMs(position, length, beats) ? FractionalPosition.Zero : length;

    /// <summary>
    ///     One undo step that fixes a D15, D90 or D91 finding on <paramref name="level" />, or null when
    ///     it has none (see the class remarks). A finding gone stale since validation gets null.
    /// </summary>
    public static IChartAction? For(ChartLevel level, ArrangementIssue issue, IList<BeatMarker> beats) => issue.Type switch
    {
        ArrangementIssueType.SustainTooCloseToNext => TrimSustain(level, issue, beats, GapOf(issue)),
        ArrangementIssueType.SustainUnderFiveMs => ClearSustain(level, issue, beats),
        ArrangementIssueType.HandShapeGap => TrimShape(level, issue, beats, GapOf(issue)),
        _ => null
    };

    /// <summary>The setting the finding was judged by; <see cref="SpacingGap.AppDefault" /> for a
    /// finding that names none.</summary>
    private static SpacingGap GapOf(ArrangementIssue issue) => MinNoteDistanceText.GapOf(issue) ?? SpacingGap.AppDefault;

    private static IChartAction? TrimSustain(ChartLevel level, ArrangementIssue issue, IList<BeatMarker> beats, SpacingGap spacing)
    {
        var positions = SoundPositions(level);
        if (issue.Note is { } note && level.Notes.Contains(note))
        {
            if (TrimmedNote(positions, note, beats, spacing) is not { } length) return null;
            return new MutateNotesAction(level.Notes, [note], n => n.Sustain = length);
        }

        if (issue.Chord is not { } chord || !level.Chords.Contains(chord)) return null;
        if (TrimmedChord(positions, chord, beats, spacing) is not { } chordLength) return null;
        var trimmed = chord.Clone();
        Trim(trimmed, chordLength);
        return new MutateChordsAction(level.Chords, [chord], [chord.Clone()], [trimmed]);
    }

    /// <summary>
    ///     Trims, in place, every sustain on <paramref name="level" /> that D90 would report and its fix
    ///     would trim, to the same length: <paramref name="spacing" /> before the next sound. Only shortens; a slide, a
    ///     Link-Next note, a bend past the new end, a chord that lets other notes pass and a sustain
    ///     under 5 ms (D91's) keep theirs. The Guitar Pro import's last pass, so a fresh import opens
    ///     without a D90 per sustained note.
    /// </summary>
    /// <returns>The notes and chords trimmed.</returns>
    public static int TrimSustainsToGap(ChartLevel level, IList<BeatMarker> beats, SpacingGap spacing)
    {
        var positions = SoundPositions(level);
        var trimmed = 0;
        foreach (var note in level.Notes)
        {
            if (IsUnderFiveMs(note.Position, note.Sustain, beats) || TrimmedNote(positions, note, beats, spacing) is not { } length)
                continue;
            note.Sustain = length;
            trimmed++;
        }

        foreach (var chord in level.Chords)
        {
            if (chord.PassOtherNotes || TrimmedChord(positions, chord, beats, spacing) is not { } length) continue;
            Trim(chord, length);
            trimmed++;
        }

        return trimmed;
    }

    private static FractionalPosition? TrimmedNote(FractionalPosition[] positions, GuitarNote note, IList<BeatMarker> beats,
        SpacingGap spacing) =>
        Trimmed(positions, note.Position, note.Sustain, beats, spacing) is { } length && CanEnd(note, note.Position + length)
            ? Kept(note.Position, length, beats)
            : null;

    private static FractionalPosition? TrimmedChord(FractionalPosition[] positions, Chord chord, IList<BeatMarker> beats,
        SpacingGap spacing) =>
        Trimmed(positions, chord.Position, chord.EndPosition - chord.Position, beats, spacing) is { } length &&
        chord.ChordNotes.All(cn => CanEnd(cn, chord.Position + length))
            ? Kept(chord.Position, length, beats)
            : null;

    private static void Trim(Chord chord, FractionalPosition length)
    {
        foreach (var chordNote in chord.ChordNotes)
            chordNote.Sustain = FractionalPosition.Min(chordNote.Sustain, length);
    }

    /// <summary>The sustain to trim to, or null when the sound is not too close (any more) or has no room.</summary>
    private static FractionalPosition? Trimmed(FractionalPosition[] positions, FractionalPosition position,
        FractionalPosition sustain, IList<BeatMarker> beats, SpacingGap spacing) =>
        After(positions, position) is { } next && LongestSustain(position, next, beats, spacing) is { } longest &&
        sustain > longest
            ? longest
            : null;

    private static bool CanEnd(GuitarNote note, FractionalPosition end) =>
        !note.LinkNext && !note.SlideTo.HasValue && !note.UnpitchedSlide && note.BendValues.All(b => b.Position < end);

    private static bool CanEnd(ChordNote note, FractionalPosition end) =>
        !note.LinkNext && !note.SlideTo.HasValue && !note.UnpitchedSlide && note.BendValues.All(b => b.Position < end);

    private static IChartAction? ClearSustain(ChartLevel level, ArrangementIssue issue, IList<BeatMarker> beats)
    {
        if (issue.Note is not { } note || !level.Notes.Contains(note) || !IsUnderFiveMs(note.Position, note.Sustain, beats))
            return null;
        if (note.LinkNext || note.SlideTo.HasValue || note.UnpitchedSlide || note.BendValues.Count > 0) return null;
        return new MutateNotesAction(level.Notes, [note], n => n.Sustain = FractionalPosition.Zero);
    }

    /// <summary>
    ///     Trims the shape to the gap and, in the same undo step, the sustains of the notes and chords
    ///     inside it that would now ring past its new end (see <see cref="SustainsCutBy" />).
    /// </summary>
    private static IChartAction? TrimShape(ChartLevel level, ArrangementIssue issue, IList<BeatMarker> beats, SpacingGap spacing)
    {
        if (issue.HandShape is not { } shape || !level.HandShapes.Contains(shape)) return null;
        var trimmed = shape.Clone();
        if (!HandShapeGap.For(level, beats, spacing).TrimToGap(trimmed)) return null;
        List<IChartAction> actions = [new MutateHandShapesAction(level.HandShapes, [shape], [shape.Clone()], [trimmed])];
        var (notes, chords) = SustainsCutBy(level, shape.Position, shape.EndPosition, trimmed.EndPosition);
        var end = trimmed.EndPosition;
        if (notes.Count > 0)
            actions.Add(new MutateNotesAction(level.Notes, notes, n => n.Sustain = Kept(n.Position, end - n.Position, beats)));
        if (chords.Count > 0)
        {
            var after = chords.Select(c => c.Clone()).ToList();
            foreach (var chord in after) Trim(chord, Kept(chord.Position, end - chord.Position, beats));
            actions.Add(new MutateChordsAction(level.Chords, chords, [.. chords.Select(c => c.Clone())], after));
        }

        return actions.Count == 1 ? actions[0] : new CompositeAction(actions);
    }

    /// <summary>
    ///     Trims, in place, the sustains <see cref="SustainsCutBy" /> finds to end on the shape's new
    ///     end, or removes one that would be under 5 ms. Tools ▸ Improve Chart's half of the D15 fix.
    /// </summary>
    /// <returns>The notes and chords trimmed.</returns>
    internal static int TrimSustainsCutBy(ChartLevel level, FractionalPosition start, FractionalPosition oldEnd,
        FractionalPosition newEnd, IList<BeatMarker> beats)
    {
        if (newEnd >= oldEnd) return 0;
        var (notes, chords) = SustainsCutBy(level, start, oldEnd, newEnd);
        foreach (var note in notes) note.Sustain = Kept(note.Position, newEnd - note.Position, beats);
        foreach (var chord in chords) Trim(chord, Kept(chord.Position, newEnd - chord.Position, beats));
        return notes.Count + chords.Count;
    }

    /// <summary>
    ///     The notes and chords a hand shape shortened from <paramref name="oldEnd" /> to
    ///     <paramref name="newEnd" /> still covers whose sustain ends past the new end but not past the
    ///     old one: they rang inside the shape before and would ring out of it now. A sustain that may
    ///     not end early (a slide, a Link-Next, a bend past the new end) is left alone.
    /// </summary>
    private static (List<GuitarNote> Notes, List<Chord> Chords) SustainsCutBy(ChartLevel level, FractionalPosition start,
        FractionalPosition oldEnd, FractionalPosition newEnd)
    {
        bool Cut(FractionalPosition position, FractionalPosition end) =>
            position >= start && position < newEnd && end > newEnd && end <= oldEnd;
        List<GuitarNote> notes = [.. level.Notes.Where(n => Cut(n.Position, n.EndPosition) && CanEnd(n, newEnd))];
        List<Chord> chords = [.. level.Chords.Where(c => Cut(c.Position, c.EndPosition) && c.ChordNotes.All(cn => CanEnd(cn, newEnd)))];
        return (notes, chords);
    }
}
