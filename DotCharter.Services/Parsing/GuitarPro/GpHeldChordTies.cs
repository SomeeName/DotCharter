using DotCharter.Services.Editing.ChordShapes;
using ChartLevel = DotCharter.Core.Domain.Project.ChartLevel;
using Chord = DotCharter.Core.Domain.Guitar.Chord;
using GuitarNote = DotCharter.Core.Domain.Guitar.GuitarNote;

namespace DotCharter.Services.Parsing.GuitarPro;

/// <summary>
///     A note added over a ringing chord. Guitar Pro writes it as one
///     beat that repeats the chord's strings as tie destinations and adds the new
///     note, so the beat looks like a bigger chord. Each tie belongs to its own
///     string: the held strings extend the chord at the chord's own start, and
///     the beat keeps only the strings struck fresh, which become a single note
///     (or a smaller chord) at the beat's own time.
///     <para>
///     The hand shape then follows the owner's rule for this figure: one shape
///     from the chord through the added note, whose grip is the chord plus the
///     added string, with the added string marked ghost (held by the hand, not
///     struck with the chord). The ghost mask lives on the hand shape, as the
///     editor's held-note grips do.
///     </para>
/// </summary>
public static class GpHeldChordTies
{
    /// <summary>A sound struck while <paramref name="Held" /> was still ringing, and the
    /// strings and frets it adds to the held grip.</summary>
    public sealed record Addition(Chord Held, object Sound, IReadOnlyDictionary<int, int> Frets);

    /// <summary>Whether every string of <paramref name="held" /> is tied into
    /// <paramref name="next" />, and <paramref name="next" /> also strikes more strings.</summary>
    internal static bool ContinuesIntoBiggerChord(Chord held, Chord next)
    {
        if (next.ChordNotes.Count <= held.ChordNotes.Count) return false;
        foreach (var heldNote in held.ChordNotes)
        {
            if (!GpPostProcessor.TiesInto(heldNote, GpPostProcessor.FindChordNoteByString(next, heldNote.StringIndex)))
                return false;
        }

        return true;
    }

    /// <summary>
    ///     Moves the tied strings of <paramref name="next" /> into <paramref name="held" />
    ///     and leaves <paramref name="next" /> with the strings struck fresh. One string
    ///     left becomes a single note in its place.
    /// </summary>
    /// <returns>Whether <paramref name="next" /> is still a chord in the level.</returns>
    internal static bool Split(ChartLevel level, Chord held, Chord next, List<Addition>? additions)
    {
        foreach (var heldNote in held.ChordNotes)
        {
            var tail = GpPostProcessor.FindChordNoteByString(next, heldNote.StringIndex)!;
            GpPostProcessor.ExtendTiedChordNote(heldNote, tail);
            next.ChordNotes.Remove(tail);
        }

        if (held.NotationDuration is { } hd && next.NotationDuration is { } nd)
            held.NotationDuration = hd + nd;

        var frets = next.ChordNotes.ToDictionary(n => n.StringIndex, n => n.Fret);
        if (next.ChordNotes.Count > 1)
        {
            additions?.Add(new Addition(held, next, frets));
            return true;
        }

        level.Chords.Remove(next);
        var note = GpPostProcessor.ToSingleNote(next, next.ChordNotes[0]);
        var index = 0;
        while (index < level.Notes.Count && level.Notes[index].Position.CompareTo(note.Position) <= 0) index++;
        level.Notes.Insert(index, note);
        additions?.Add(new Addition(held, note, frets));
        return false;
    }

    /// <summary>
    ///     Widens the hand shape of each held chord to cover the notes struck over it:
    ///     the grip gains the added strings, those strings are marked ghost, and the
    ///     shape lasts as long as the chord's tie. An addition a tie folded into an
    ///     earlier note, one struck after the chord's tie ended, or one that refrets a
    ///     string the grip already holds is left alone.
    /// </summary>
    internal static void WidenHandShapes(IChordNamingPolicy policy, ChartLevel level, Arrangement arrangement, IReadOnlyList<Addition> additions,
        IReadOnlyDictionary<Chord, FractionalPosition> heldEnds, GpAuthoredFingering? authoredFingers,
        ChordNamingOptions? naming)
    {
        foreach (var addition in additions)
        {
            if (!StillInLevel(level, addition.Sound)) continue;
            var heldEnd = heldEnds[addition.Held];
            if (SoundPosition(addition.Sound).CompareTo(heldEnd) >= 0) continue;
            var shape = level.HandShapes.FirstOrDefault(h => h.Position.CompareTo(addition.Held.Position) == 0);
            var template = shape == null ? null : arrangement.FindChordTemplate(shape.TemplateId);
            if (shape == null || template == null) continue;

            var frets = new Dictionary<int, int>(template.Frets);
            var ghosts = shape.GetGhostMask(template);
            if (!AddStrings(frets, addition.Frets, ref ghosts)) continue;

            var grip = GpHandShapeBuilder.FindOrCreateTemplate(policy, arrangement, frets, null, authoredFingers, naming);
            shape.TemplateId = grip.Id;
            shape.GhostMask = ghosts;
            // The chord shape stopped at the added note; the grip is held until the chord's tie ends.
            if (shape.EndPosition.CompareTo(heldEnd) < 0) shape.EndPosition = heldEnd;
        }
    }

    /// <summary>Where each held chord's tied sound ends, read before the hand-shape pass
    /// turns the chords into short strikes.</summary>
    internal static Dictionary<Chord, FractionalPosition> HeldEnds(IReadOnlyList<Addition> additions)
    {
        var ends = new Dictionary<Chord, FractionalPosition>();
        foreach (var addition in additions)
            ends[addition.Held] = addition.Held.EndPosition;
        return ends;
    }

    private static bool AddStrings(Dictionary<int, int> frets, IReadOnlyDictionary<int, int> added, ref int ghosts)
    {
        foreach (var (stringIndex, fret) in added)
        {
            if (frets.ContainsKey(stringIndex)) return false;
            frets[stringIndex] = fret;
            ghosts |= ChordTemplate.GhostBit(stringIndex);
        }

        return true;
    }

    private static bool StillInLevel(ChartLevel level, object sound) => sound switch
    {
        GuitarNote note => level.Notes.Contains(note),
        Chord chord => level.Chords.Contains(chord),
        _ => false
    };

    private static FractionalPosition SoundPosition(object sound) => sound switch
    {
        GuitarNote note => note.Position,
        Chord chord => chord.Position,
        _ => FractionalPosition.Zero
    };
}
