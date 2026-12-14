using DotCharter.Services.Editing.Anchors;
using DotCharter.Services.State;
using Codes = DotCharter.Services.Editing.Proposals.ChartProposalRejectionCodes;

namespace DotCharter.Services.Editing.Proposals;

/// <summary>
///     The move edits of a <see cref="NotesStep" />: a note to another time, string or fret, or a chord (and a hand shape
///     starting on it) to another time, as the editor's move verbs do (<see cref="SoundTimeMove" /> carries the bends).
/// </summary>
internal static class NoteMoves
{
    public static NoteEditPlan Note(NoteEditScope scope, NoteEdit edit)
    {
        var level = scope.Level;
        if (level.Notes.FirstOrDefault(n => n.Position == edit.At && n.StringIndex == edit.String) is not { } note)
            return NoteEditPlans.Missing($"note on string {edit.String}");
        if (edit.NewAt is null && edit.NewString is null && edit.NewFret is null)
            return NoteEditPlan.Refused(Codes.Malformed, "move needs newAt, newString or newFret");
        var at = edit.NewAt ?? note.Position;
        var s = edit.NewString ?? note.StringIndex;
        var fret = edit.NewFret ?? note.Fret;
        if (NoteEditPlans.Strings(scope, s) is { } badString) return badString;
        if (NoteEditPlans.Frets(fret) is { } badFret) return badFret;
        if (NoteEditPlans.Taken(level, at, s, note)) return NoteEditPlans.Overlap(at, s);

        var next = note.Clone();
        SoundTimeMove.MoveTo(next, at);
        next.StringIndex = s;
        next.Fret = fret;
        var moveAction = new MutateNotesAction(level.Notes, [note], [note.Clone()], [next], scope.PostPass);
        var carried = AnchorCarry.Under(level.Anchors, level.Notes, level.Chords, [note], [], _ => at);
        return NoteEditPlan.Of(carried.Count == 0 ? moveAction : new CompositeAction([moveAction, AnchorMove(level, carried, at)]));
    }

    /// <summary>The anchors that travel with a moved sound onto its new position.</summary>
    private static IChartAction AnchorMove(ChartLevel level, IReadOnlyList<FretAnchor> carried, FractionalPosition at) =>
        new MutateAnchorsAction(level.Anchors, carried, carried.Select(a => a.Clone()), carried.Select(a =>
        {
            var copy = a.Clone();
            copy.Position = at;
            return copy;
        }).ToList());

    public static NoteEditPlan Chord(NoteEditScope scope, NoteEdit edit)
    {
        var level = scope.Level;
        if (level.Chords.FirstOrDefault(c => c.Position == edit.At) is not { } chord) return NoteEditPlans.Missing("chord");
        if (edit.NewString is not null || edit.NewFret is not null || edit.NewAt is not { } at)
            return NoteEditPlan.Refused(Codes.Malformed, "a chord (no string) moves in time only: give newAt");
        if (NoteEditPlans.Taken(level, at, null, chord)) return NoteEditPlans.Overlap(at, null);

        var next = chord.Clone();
        SoundTimeMove.MoveTo(next, at);
        var actions = new List<IChartAction> { new MutateChordsAction(level.Chords, [chord], [chord.Clone()], [next], scope.PostPass) };
        var carried = AnchorCarry.Under(level.Anchors, level.Notes, level.Chords, [], [chord], _ => at);
        if (carried.Count > 0) actions.Add(AnchorMove(level, carried, at));
        var shapes = level.HandShapes.Where(h => h.Position == edit.At).ToList();
        if (shapes.Count == 0) return NoteEditPlan.Of(new CompositeAction(actions));

        var delta = at - edit.At;
        var moved = shapes.Select(h =>
        {
            var copy = h.Clone();
            copy.Position += delta;
            copy.EndPosition += delta;
            return copy;
        }).ToList();
        if (moved.Any(m => level.HandShapes.Any(o => !shapes.Contains(o) && o.Position < m.EndPosition && m.Position < o.EndPosition)))
            return NoteEditPlan.Refused(Codes.Overlap, "the chord's hand shape would cross another one");
        actions.Add(new MutateHandShapesAction(level.HandShapes, shapes, shapes.Select(h => h.Clone()), moved, scope.PostPass));
        return NoteEditPlan.Of(new CompositeAction(actions));
    }
}

/// <summary>
///     The set edits of a <see cref="NotesStep" />: sustain and techniques on a note, a chord's note on one string, every
///     note of a chord, or every note at one position, as the inspector's technique chips and sustain field do.
/// </summary>
internal static class NoteSets
{
    public static NoteEditPlan Plan(NoteEditScope scope, NoteEdit edit)
    {
        if (edit.EndAt is null && edit.Techniques is null) return NoteEditPlan.Refused(Codes.Malformed, "set needs endAt or techniques");
        var level = scope.Level;
        var notes = level.Notes.Where(n => n.Position == edit.At && (edit.String is null || n.StringIndex == edit.String)).ToList();
        var chord = level.Chords.FirstOrDefault(c => c.Position == edit.At &&
                                                    (edit.String is null || c.ChordNotes.Any(n => n.StringIndex == edit.String)));
        if (chord is not null && (edit.String is not null || notes.Count == 0)) return Chord(scope, chord, edit);
        if (notes.Count == 0) return NoteEditPlans.Missing("note or chord");

        if (edit.Techniques?.Strum is not null) return NoteEditPlan.Refused(Codes.Malformed, "strum is a chord's: there is no chord there");
        var next = notes.Select(n => n.Clone()).ToList();
        foreach (var n in next)
        {
            if (Change(n, edit.At, edit) is { } refused) return refused;
        }

        return NoteEditPlan.Of(new MutateNotesAction(level.Notes, notes, notes.Select(n => n.Clone()), next, scope.PostPass));
    }

    /// <summary>Writes the edit's sustain and techniques onto <paramref name="sound" />; the refusal when one cannot be.</summary>
    public static NoteEditPlan? Change(IGuitarSound sound, FractionalPosition at, NoteEdit edit)
    {
        if (edit.EndAt is { } end)
        {
            if (end < at) return NoteEditPlan.Refused(Codes.Malformed, "endAt is before the note");
            sound.Sustain = end - at;
            if (sound is ChordNote chordNote) chordNote.ExplicitSustain = end > at;
        }

        return edit.Techniques is { } t ? NoteTechniqueWriter.Write(sound, at, t) : null;
    }

    private static NoteEditPlan Chord(NoteEditScope scope, Chord chord, NoteEdit edit)
    {
        var next = chord.Clone();
        next.Strum = edit.Techniques?.Strum ?? next.Strum;
        foreach (var n in next.ChordNotes.Where(n => edit.String is null || n.StringIndex == edit.String))
        {
            if (Change(n, chord.Position, edit) is { } refused) return refused;
        }

        return NoteEditPlan.Of(new MutateChordsAction(scope.Level.Chords, [chord], [chord.Clone()], [next], scope.PostPass));
    }
}
