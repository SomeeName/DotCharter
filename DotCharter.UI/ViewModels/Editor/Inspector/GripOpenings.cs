using DotCharter.Services.Editing.ChordShapes;
using DotCharter.Services.Editing.Highway.HighwayCommands;

namespace DotCharter.UI.ViewModels.Editor.Inspector;

/// <summary>One sound struck at an opening: its string, its fret and whether the fret hand mutes it.</summary>
internal readonly record struct GripSound(int StringIndex, int Fret, bool Muted);

/// <summary>
///     What a target strikes at its opening, the Shape page's Note column: a chord, or the loose notes a hand shape
///     opens on (a single note under a let-ring grip). Exactly one of <see cref="Chord" /> and <see cref="Notes" />
///     holds the sounds.
/// </summary>
internal sealed record GripOpening(ChartLevel Level, Chord? Chord, IReadOnlyList<GuitarNote> Notes)
{
    internal FractionalPosition Position => Chord?.Position ?? Notes[0].Position;

    internal IEnumerable<GripSound> Sounds => Chord != null
        ? Chord.ChordNotes.Select(n => new GripSound(n.StringIndex, n.Fret, n.Mute == MuteType.Full))
        : Notes.Select(n => new GripSound(n.StringIndex, n.Fret, n.Mute == MuteType.Full));
}

/// <summary>
///     The Note column's openings and its edits: re-fret, add and remove a note at a shape's opening. A note added to
///     a single note makes a chord, a chord that loses its second-to-last note becomes a single note, and every chord
///     whose notes changed is bound to a template resolved or created by shape (a shared template is never mutated).
/// </summary>
internal static class GripOpenings
{
    /// <summary>The chord on the shape's first onset; null when loose notes (or nothing) open it.</summary>
    internal static Chord? OpeningChord(ChartLevel level, HandShape shape)
    {
        var chord = level.Chords.Where(c => shape.Covers(c.Position)).MinBy(c => c.Position);
        return chord != null && level.Notes.Any(n => n.Position < chord.Position && shape.Covers(n.Position)) ? null : chord;
    }

    /// <summary>
    ///     The chord targets, then the loose-note opening of every target hand shape that covers no target chord. A
    ///     shape with a chord on the rung keeps that chord as its Note column, as before.
    /// </summary>
    internal static IReadOnlyList<GripOpening> Resolve(GripInspectorTargets targets)
    {
        var openings = targets.Chords.Select(t => new GripOpening(t.Level, t.Chord, [])).ToList();
        var seen = new HashSet<GuitarNote>(ReferenceEqualityComparer.Instance);
        foreach (var group in targets.Shapes.Where(t => t.Fields == GripShapeFields.All).GroupBy(t => t.Level))
        {
            var index = new OnsetIndex(group.Key);
            foreach (var target in group)
            {
                var shape = target.Shape;
                if (targets.Chords.Any(t => ReferenceEquals(t.Level, group.Key) && shape.Covers(t.Chord.Position))) continue;
                var notes = index.OpeningNotes(shape);
                if (notes.Length > 0 && seen.Add(notes[0])) openings.Add(new GripOpening(group.Key, null, notes));
            }
        }

        return openings;
    }

    /// <summary>The opening's sounds after the draft: re-fretted, removed and added notes applied.</summary>
    internal static GripSound[] Project(GripOpening opening, GripInspectorDraft draft)
    {
        var sounds = opening.Sounds.Where(s => !draft.RemovedNotes.Contains(s.StringIndex))
            .Select(s => s with { Fret = draft.ChordFrets.GetValueOrDefault(s.StringIndex, s.Fret) })
            .ToList();
        foreach (var (index, fret) in draft.AddedNotes)
            if (sounds.All(s => s.StringIndex != index)) sounds.Add(new GripSound(index, fret, false));
        return [.. sounds.OrderBy(s => s.StringIndex)];
    }

    /// <summary>The chord after the draft (a copy), or null when the draft changes none of its notes.</summary>
    internal static Chord? Reshape(Chord chord, GripInspectorDraft draft)
    {
        var next = GripEdit.Refret(chord, draft.ChordFrets);
        var removed = chord.ChordNotes.Where(n => draft.RemovedNotes.Contains(n.StringIndex))
            .Select(n => n.StringIndex).ToArray();
        var added = draft.AddedNotes.Where(a => chord.ChordNotes.All(n => n.StringIndex != a.Key)).ToArray();
        if (removed.Length == 0 && added.Length == 0) return next;

        next ??= chord.Clone();
        foreach (var index in removed) next.ChordNotes.Remove(next.ChordNotes.First(n => n.StringIndex == index));
        var sustain = Sustain(chord.ChordNotes.Select(n => n.Sustain));
        foreach (var (index, fret) in added)
            next.ChordNotes.Add(new ChordNote { StringIndex = index, Fret = fret, Sustain = sustain });
        var ordered = next.ChordNotes.OrderBy(n => n.StringIndex).ToArray();
        next.ChordNotes.Clear();
        foreach (var note in ordered) next.ChordNotes.Add(note);
        return next;
    }

    /// <summary>
    ///     A chord left with one note by the draft becomes that single note: the chord goes, the note takes its place.
    ///     Null when <paramref name="next" /> still holds two or more notes.
    /// </summary>
    internal static IChartAction? Collapse(ChartLevel level, Chord chord, Chord next) =>
        next.ChordNotes.Count != 1 ? null : new CompositeAction(
        [
            new RemoveChordsAction(level.Chords, [chord]),
            new AddNotesAction(level.Notes, [SoundConversion.ToGuitarNote(next.ChordNotes[0], next)])
        ]);

    /// <summary>
    ///     The draft written to a loose-note opening: re-fretted and removed notes in place, or, when a note is added,
    ///     the notes and the new one as ONE chord bound to a template resolved or created by its frets.
    /// </summary>
    internal static IEnumerable<IChartAction> SaveNotes(IChordNamingPolicy policy, Arrangement arrangement, GripOpening opening, GripInspectorDraft draft,
        List<ChordTemplate> minted, ArrangementFingeringStyle songStyle)
    {
        var level = opening.Level;
        var notes = opening.Notes.Where(level.Notes.Contains).ToArray();
        if (notes.Length == 0) yield break;
        var removed = notes.Where(n => draft.RemovedNotes.Contains(n.StringIndex)).ToArray();
        var kept = notes.Except(removed).ToArray();
        var added = draft.AddedNotes.Where(a => notes.All(n => n.StringIndex != a.Key)).ToArray();
        if (added.Length == 0)
        {
            var refret = kept.Where(n => draft.ChordFrets.TryGetValue(n.StringIndex, out var fret) && fret != n.Fret).ToArray();
            if (refret.Length > 0)
            {
                yield return new MutateNotesAction(level.Notes, refret, refret.Select(n => n.Clone()), refret.Select(n =>
                {
                    var next = n.Clone();
                    next.Fret = draft.ChordFrets[n.StringIndex];
                    return next;
                }));
            }
            if (removed.Length > 0) yield return new RemoveNotesAction(level.Notes, removed);
            yield break;
        }

        var chord = new Chord { Position = opening.Position, TemplateId = -1 };
        foreach (var note in kept)
        {
            var chordNote = SoundConversion.ToChordNote(note);
            chordNote.Fret = draft.ChordFrets.GetValueOrDefault(note.StringIndex, note.Fret);
            chord.ChordNotes.Add(chordNote);
        }
        var sustain = Sustain(kept.Select(n => n.Sustain));
        foreach (var (index, fret) in added) chord.ChordNotes.Add(new ChordNote { StringIndex = index, Fret = fret, Sustain = sustain });
        var ordered = chord.ChordNotes.OrderBy(n => n.StringIndex).ToArray();
        chord.ChordNotes.Clear();
        foreach (var note in ordered) chord.ChordNotes.Add(note);
        chord.TemplateId = ChordTemplateResolver.ResolveForChord(policy, arrangement, chord, minted, songStyle).Id;
        yield return new RemoveNotesAction(level.Notes, notes);
        yield return new AddChordsAction(level.Chords, [chord]);
    }

    // An added note rings as long as the longest note already struck there, so the chord keeps one length.
    private static FractionalPosition Sustain(IEnumerable<FractionalPosition> sustains) =>
        sustains.DefaultIfEmpty(FractionalPosition.Zero).Max();

    /// <summary>The level's onsets in time order, so many shapes find their openings without a scan each.</summary>
    private sealed class OnsetIndex(ChartLevel level)
    {
        private readonly ILookup<FractionalPosition, GuitarNote> _notes = level.Notes.ToLookup(n => n.Position);
        private readonly HashSet<FractionalPosition> _chords = [.. level.Chords.Select(c => c.Position)];
        private readonly FractionalPosition[] _positions = level.Notes.Select(n => n.Position)
            .Concat(level.Chords.Select(c => c.Position)).Distinct().Order().ToArray();

        internal GuitarNote[] OpeningNotes(HandShape shape)
        {
            var first = Array.BinarySearch(_positions, shape.Position);
            if (first < 0) first = ~first;
            if (first == _positions.Length || !shape.Covers(_positions[first]) || _chords.Contains(_positions[first])) return [];
            return [.. _notes[_positions[first]].OrderBy(n => n.StringIndex)];
        }
    }
}
