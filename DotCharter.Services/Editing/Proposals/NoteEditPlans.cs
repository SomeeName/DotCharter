using DotCharter.Services.State;
using Codes = DotCharter.Services.Editing.Proposals.ChartProposalRejectionCodes;

namespace DotCharter.Services.Editing.Proposals;

/// <summary>
///     The edits of a <see cref="NotesStep" />, one plan per <see cref="NoteEditKind" />, each made of the editor's own
///     note, chord and hand-shape actions with the scope's spacing pass after them. A field the kind does not take, a
///     fret off the neck, a string the arrangement lacks and a sound landing on another are refused, never repaired.
/// </summary>
internal static class NoteEditPlans
{
    public static NoteEditPlan Plan(NoteEditScope scope, NoteEdit edit)
    {
        if (Unexpected(edit) is { } field) return NoteEditPlan.Refused(Codes.Malformed, $"{edit.Kind} does not take {field}");
        if (edit.String is { } s && Strings(scope, s) is { } badString) return badString;
        return edit.Kind switch
        {
            NoteEditKind.Add => Add(scope, edit),
            NoteEditKind.Delete => Delete(scope, edit),
            NoteEditKind.Move => edit.String is null ? NoteMoves.Chord(scope, edit) : NoteMoves.Note(scope, edit),
            NoteEditKind.Set => NoteSets.Plan(scope, edit),
            _ => Copy(scope, edit)
        };
    }

    public static NoteEditPlan? Strings(NoteEditScope scope, int s) => s >= 0 && s < scope.Strings
        ? null
        : NoteEditPlan.Refused(Codes.StringRange, $"string {s} is not on this arrangement (0 to {scope.Strings - 1})");

    public static NoteEditPlan? Frets(int fret) => fret is >= 0 and <= FretLimits.MaxFret
        ? null
        : NoteEditPlan.Refused(Codes.FretRange, $"fret {fret} is not on the neck (0 to {FretLimits.MaxFret})");

    /// <summary>Whether a single note on <paramref name="s" /> or a chord is at <paramref name="at" />, leaving out <paramref name="self" />.</summary>
    public static bool Taken(ChartLevel level, FractionalPosition at, int? s, object? self = null) =>
        level.Chords.Any(c => c.Position == at && !ReferenceEquals(c, self)) ||
        level.Notes.Any(n => n.Position == at && (s is null || n.StringIndex == s) && !ReferenceEquals(n, self));

    public static NoteEditPlan Overlap(FractionalPosition at, int? s) =>
        NoteEditPlan.Refused(Codes.Overlap, s is { } str ? $"a note on string {str} or a chord is already there" : "a note or chord is already there");

    public static NoteEditPlan Missing(string what) => NoteEditPlan.Refused(Codes.UnknownSound, $"there is no {what} there");

    // The fields each kind takes; any other one set is refused, the strict shape every proposal has.
    private static string? Unexpected(NoteEdit e)
    {
        (string Name, bool Set, NoteEditKind[] TakenBy)[] fields =
        [
            ("fret", e.Fret is not null, [NoteEditKind.Add]),
            ("endAt", e.EndAt is not null, [NoteEditKind.Add, NoteEditKind.Set]),
            ("techniques", e.Techniques is not null, [NoteEditKind.Add, NoteEditKind.Set]),
            ("newAt", e.NewAt is not null, [NoteEditKind.Move]),
            ("newString", e.NewString is not null, [NoteEditKind.Move]),
            ("newFret", e.NewFret is not null, [NoteEditKind.Move]),
            ("through", e.Through is not null, [NoteEditKind.Delete, NoteEditKind.Copy]),
            ("pasteAt", e.PasteAt is not null, [NoteEditKind.Copy]),
            ("templateId", e.TemplateId is not null, [NoteEditKind.Delete]),
            ("chord", e.Chord is not null, [NoteEditKind.Delete]),
            ("string", e.String is not null, [NoteEditKind.Add, NoteEditKind.Delete, NoteEditKind.Move, NoteEditKind.Set])
        ];
        return fields.FirstOrDefault(f => f.Set && !f.TakenBy.Contains(e.Kind)).Name;
    }

    private static NoteEditPlan Add(NoteEditScope scope, NoteEdit edit)
    {
        if (edit.String is not { } s || edit.Fret is not { } fret) return NoteEditPlan.Refused(Codes.Malformed, "add needs string and fret");
        if (Frets(fret) is { } badFret) return badFret;
        if (Taken(scope.Level, edit.At, s)) return Overlap(edit.At, s);
        var note = new GuitarNote { Position = edit.At, StringIndex = s, Fret = fret };
        if (NoteSets.Change(note, edit.At, edit) is { } refused) return refused;
        return NoteEditPlan.Of(new AddNotesAction(scope.Level.Notes, [note], scope.PostPass));
    }

    private static NoteEditPlan Delete(NoteEditScope scope, NoteEdit edit)
    {
        var level = scope.Level;
        if (edit.Through is { } through)
        {
            if (edit.String is not null || through <= edit.At)
                return NoteEditPlan.Refused(Codes.Malformed, "a range delete takes no string and ends after it starts");
            bool In(FractionalPosition p) => p >= edit.At && p < through;
            return Removal(scope, [.. level.Notes.Where(n => In(n.Position))], [.. level.Chords.Where(c => In(c.Position))],
                [.. level.HandShapes.Where(h => In(h.Position))]);
        }

        if (edit.TemplateId is not null || edit.Chord is not null) return OneChord(scope, edit);
        var notes = level.Notes.Where(n => n.Position == edit.At && (edit.String is null || n.StringIndex == edit.String)).ToList();
        var chords = edit.String is null ? level.Chords.Where(c => c.Position == edit.At).ToList() : [];
        return Removal(scope, notes, chords, []);
    }

    // One chord of those at `at`: the one on that template (the first when several are) or the one at that index, in the
    // order the level holds them.
    private static NoteEditPlan OneChord(NoteEditScope scope, NoteEdit edit)
    {
        if (edit.String is not null || edit.Through is not null || (edit.TemplateId is not null && edit.Chord is not null))
            return NoteEditPlan.Refused(Codes.Malformed, "a one-chord delete takes templateId or chord, and no string or through");
        var here = scope.Level.Chords.Where(c => c.Position == edit.At).ToList();
        var chord = edit.Chord is { } index
            ? index >= 0 && index < here.Count ? here[index] : null
            : here.FirstOrDefault(c => c.TemplateId == edit.TemplateId);
        return chord is null ? Missing(edit.Chord is { } i ? $"chord {i}" : $"chord on template {edit.TemplateId}") : Removal(scope, [], [chord], []);
    }

    private static NoteEditPlan Removal(NoteEditScope scope, List<GuitarNote> notes, List<Chord> chords, List<HandShape> shapes)
    {
        if (notes.Count + chords.Count == 0) return Missing("note or chord");
        var actions = new List<IChartAction>();
        if (notes.Count > 0) actions.Add(new RemoveNotesAction(scope.Level.Notes, notes, scope.PostPass));
        if (chords.Count > 0) actions.Add(new RemoveChordsAction(scope.Level.Chords, chords, scope.PostPass));
        if (shapes.Count > 0) actions.Add(new RemoveHandShapesAction(scope.Level.HandShapes, shapes, scope.PostPass));
        return NoteEditPlan.Of(new CompositeAction(actions));
    }

    // The clipboard's own shift (ClipboardPayload.ShiftedTo), so a copy keeps its rhythm in beats as a paste does.
    private static NoteEditPlan Copy(NoteEditScope scope, NoteEdit edit)
    {
        if (edit.Through is not { } through || edit.PasteAt is not { } pasteAt || through <= edit.At)
            return NoteEditPlan.Refused(Codes.Malformed, "copy needs through (after at) and pasteAt");
        var level = scope.Level;
        bool In(FractionalPosition p) => p >= edit.At && p < through;
        var source = new ClipboardPayload
        {
            BasePosition = edit.At,
            Notes = [.. level.Notes.Where(n => In(n.Position))],
            Chords = [.. level.Chords.Where(c => In(c.Position))],
            HandShapes = [.. level.HandShapes.Where(h => In(h.Position))]
        };
        if (source.Notes.Count + source.Chords.Count == 0) return Missing("note or chord in that range");
        var pasted = source.ShiftedTo(pasteAt);
        if (pasted.Notes.FirstOrDefault(n => Taken(level, n.Position, n.StringIndex)) is { } note) return Overlap(note.Position, note.StringIndex);
        if (pasted.Chords.FirstOrDefault(c => Taken(level, c.Position, null)) is { } chord) return Overlap(chord.Position, null);
        if (pasted.HandShapes.Any(h => level.HandShapes.Any(o => o.Position < h.EndPosition && h.Position < o.EndPosition)))
            return NoteEditPlan.Refused(Codes.Overlap, "a pasted hand shape would cross one already there");
        var actions = new List<IChartAction>();
        if (pasted.Notes.Count > 0) actions.Add(new AddNotesAction(level.Notes, pasted.Notes, scope.PostPass));
        if (pasted.Chords.Count > 0) actions.Add(new AddChordsAction(level.Chords, pasted.Chords, scope.PostPass));
        if (pasted.HandShapes.Count > 0) actions.Add(new AddHandShapesAction(level.HandShapes, pasted.HandShapes, scope.PostPass));
        return NoteEditPlan.Of(new CompositeAction(actions));
    }
}
