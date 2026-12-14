using DotCharter.Core.Domain.Events;
using DotCharter.Core.Domain.Primitives;
using DotCharter.Core.Domain.Project;
using DotCharter.Core.Charts;
using DotCharter.Core.Fretboard;
using DotCharter.Core.Utilities;

namespace DotCharter.Core.Domain.Guitar;

/// <summary>
///     The slide-in mark in Rocksmith's terms (<see cref="IGuitarSound.SlideIn" />). Rocksmith has no slide-in, so a
///     marked note is played there as a short note a few frets below or above that slides into it: the start note takes
///     the front of the beat (a 16th note, never more than half the note) and the marked note moves back by as much.
///     The start fret is the charter's own (<see cref="IGuitarSound.SlideInFret" />) when set; otherwise the sliding
///     finger stays the same finger, so the slide starts where that finger was in the hand position before the note
///     (<see cref="StartFret(IGuitarSound, FractionalPosition, FractionalPosition, IList{FretAnchor}, int, int)" />).
///     This is the ONE place that translation happens. The Rocksmith XML and SNG writers, the package build and the 3D
///     preview read the chart through here; the chart itself, the Guitar Pro export and the sheet keep the mark.
///     <para>
///         A slide-in on a chord string becomes a start note on that string; when two or more strings of one chord
///         slide in, the start is a chord of those strings, with a chord shape of the same frets and its own hand
///         shape, and the chord's hand shape starts where the chord now does.
///     </para>
/// </summary>
public static class RocksmithSlideIns
{
    /// <summary>How many frets below or above the note the slide starts, unless the charter sets another (Log Charter's 2; EOF uses 1).</summary>
    public const int DefaultFretDistance = 2;

    /// <summary>The smallest start distance: a slide of 0 frets is no slide.</summary>
    public const int MinFretDistance = 1;

    /// <summary>The largest start distance: a start further away than 3 frets reads as a written slide, not an ornament.</summary>
    public const int MaxFretDistance = 3;

    /// <summary>The start note's length in quarter notes: a 16th note, what EOF writes for a slide-in.</summary>
    public static readonly Fraction LeadIn = new(1, 4);

    /// <summary>True when any sound of the arrangement carries a slide-in mark.</summary>
    public static bool Any(Arrangement arrangement) => arrangement.Levels.Any(HasAny);

    /// <summary>True when any note or chord string of the level carries a slide-in mark.</summary>
    public static bool HasAny(ChartLevel level) =>
        level.Notes.Any(n => n.SlideIn != SlideInDirection.None)
        || level.Chords.Any(c => c.ChordNotes.Any(cn => cn.SlideIn != SlideInDirection.None));

    /// <summary>
    ///     The fret a marked sound's slide starts on when no hand position is known: the charter's start fret when set,
    ///     otherwise <paramref name="fretDistance" /> frets away. Null when it cannot slide in: no mark, an open string,
    ///     or a start below the capo or past the neck.
    /// </summary>
    public static int? StartFret(IGuitarSound sound, int fretDistance, int capo) =>
        StartFret(sound, FractionalPosition.Zero, FractionalPosition.Zero, null, fretDistance, capo);

    /// <summary>
    ///     The fret a marked sound's slide starts on. In order:
    ///     <list type="number">
    ///         <item>the charter's own start fret (<see cref="IGuitarSound.SlideInFret" />), when it lies on the mark's side;</item>
    ///         <item>
    ///             the hand rule: the sliding finger stays the same finger, so the start is the previous FHP + the landing
    ///             finger - 1, where the landing finger is the fret - the note's FHP + 1. The previous FHP is the last
    ///             anchor before <paramref name="at" />, the note's FHP the last one up to <paramref name="landsAt" />
    ///             (the generator puts the shift on the landing, after the start note);
    ///         </item>
    ///         <item><paramref name="fretDistance" /> frets away, when there is no hand shift or it goes the other way.</item>
    ///     </list>
    ///     Null when it cannot slide in: no mark, an open string, or no start above the capo and on the neck.
    /// </summary>
    public static int? StartFret(IGuitarSound sound, FractionalPosition at, FractionalPosition landsAt,
        IList<FretAnchor>? anchors, int fretDistance, int capo)
    {
        var direction = sound.SlideIn switch
        {
            SlideInDirection.FromBelow => -1,
            SlideInDirection.FromAbove => 1,
            _ => 0
        };
        if (direction == 0 || sound.Fret <= 0) return null;
        var lowest = capo > 0 ? capo + 1 : 1;

        bool Playable(int start) => Math.Sign(start - sound.Fret) == direction && start >= lowest && start <= FretLimits.MaxFret;

        if (sound.SlideInFret is { } own && Playable(own)) return own;
        if (HandStart(sound.Fret, at, landsAt, anchors) is { } hand && Playable(hand)) return hand;
        var start = sound.Fret + direction * Math.Clamp(fretDistance, MinFretDistance, MaxFretDistance);
        return Playable(start) ? start : null;
    }

    /// <summary>Previous FHP + landing finger - 1, or null without an anchor on both sides of the slide.</summary>
    private static int? HandStart(int fret, FractionalPosition at, FractionalPosition landsAt, IList<FretAnchor>? anchors)
    {
        if (anchors is not { Count: > 0 }) return null;
        FretAnchor? before = null, landing = null;
        // Indexed reads: the 3D preview calls this off the UI thread.
        for (var i = 0; i < anchors.Count; i++)
        {
            var anchor = anchors[i];
            if (anchor.Position.CompareTo(at) < 0 && (before == null || anchor.Position.CompareTo(before.Position) > 0))
                before = anchor;
            if (anchor.Position.CompareTo(landsAt) <= 0 && (landing == null || anchor.Position.CompareTo(landing.Position) >= 0))
                landing = anchor;
        }

        if (before == null || landing == null) return null;
        var landingFinger = fret - landing.Fret + 1;
        return before.Fret + landingFinger - 1;
    }

    /// <summary>
    ///     The arrangement as Rocksmith plays it: the same instance when nothing is marked (so an unmarked chart
    ///     exports exactly as before), otherwise a copy with every slide-in turned into its start note and the marks
    ///     cleared, so calling this twice is the same as calling it once.
    /// </summary>
    public static Arrangement ForRocksmith(Arrangement arrangement, int fretDistance = DefaultFretDistance)
    {
        if (!Any(arrangement)) return arrangement;
        var copy = ChartProjectCloner.CloneArrangement(arrangement, retainIdentities: true);
        foreach (var level in copy.Levels) ApplyInPlace(copy, level, fretDistance);
        return copy;
    }

    /// <summary>
    ///     The project as Rocksmith-bound writers see it: the same instance when nothing is marked, otherwise a copy
    ///     whose arrangements went through <see cref="ForRocksmith(Arrangement, int)" />.
    /// </summary>
    public static ChartProject ForRocksmith(ChartProject project, int fretDistance = DefaultFretDistance)
    {
        if (!project.Arrangements.Any(Any)) return project;
        var copy = ChartProjectCloner.Clone(project, retainIdentities: true);
        for (var i = 0; i < copy.Arrangements.Count; i++)
            copy.Arrangements[i] = ForRocksmith(copy.Arrangements[i], fretDistance);
        return copy;
    }

    /// <summary>Where a start note goes: on the marked sound's beat, a 16th note long, never more than half the sound.</summary>
    public static FractionalPosition LeadLength(FractionalPosition writtenLength)
    {
        var lead = new FractionalPosition(0, LeadIn);
        if (writtenLength.CompareTo(FractionalPosition.Zero) <= 0) return lead;
        var half = writtenLength * new Fraction(1, 2);
        return lead.CompareTo(half) > 0 ? half : lead;
    }

    private static FractionalPosition Written(Fraction? notation, FractionalPosition sustain) =>
        notation is { } value ? new FractionalPosition(0, value) : sustain;

    private static FractionalPosition Shorten(FractionalPosition sustain, FractionalPosition by)
    {
        var result = sustain - by;
        return result.CompareTo(FractionalPosition.Zero) > 0 ? result : FractionalPosition.Zero;
    }

    /// <summary>
    ///     Turns the slide-ins of <paramref name="level" /> into start notes IN PLACE, adding any chord shape a start
    ///     chord needs to <paramref name="arrangement" /> (whose capo bounds the start frets). Only for a copy the caller
    ///     owns; writers go through <see cref="ForRocksmith(Arrangement, int)" />. The start frets follow the level's
    ///     anchors unless <paramref name="followHand" /> is false (the FHP generator, which is working those anchors out).
    /// </summary>
    public static void ApplyInPlace(Arrangement arrangement, ChartLevel level, int fretDistance, bool followHand = true)
    {
        var anchors = followHand ? level.Anchors.ToList() : null;
        var addedNotes = new List<GuitarNote>();
        foreach (var target in level.Notes.OrderBy(n => n.Position).ToList())
        {
            if (target.SlideIn == SlideInDirection.None) continue;
            var lead = LeadLength(Written(target.NotationDuration, target.Sustain));
            var start = StartFret(target, target.Position, target.Position + lead, anchors, fretDistance, arrangement.Capo);
            target.SlideIn = SlideInDirection.None;
            target.SlideInFret = null;
            if (start is not { } startFret) continue;
            if (lead.CompareTo(FractionalPosition.Zero) <= 0) continue;
            addedNotes.Add(StartNote(target.StringIndex, startFret, target.Fret, target.Position, lead));
            target.Position += lead;
            target.Sustain = Shorten(target.Sustain, lead);
        }

        var addedChords = new List<Chord>();
        foreach (var chord in level.Chords.OrderBy(c => c.Position).ToList())
        {
            if (!chord.ChordNotes.Any(cn => cn.SlideIn != SlideInDirection.None)) continue;
            var lead = LeadLength(Written(chord.NotationDuration, chord.GetMaxSustain()));
            List<(ChordNote Target, int StartFret)>? pairs = null;
            foreach (var cn in chord.ChordNotes)
            {
                var start = StartFret(cn, chord.Position, chord.Position + lead, anchors, fretDistance, arrangement.Capo);
                cn.SlideIn = SlideInDirection.None;
                cn.SlideInFret = null;
                if (start is { } startFret) (pairs ??= []).Add((cn, startFret));
            }

            if (pairs == null) continue;
            if (lead.CompareTo(FractionalPosition.Zero) <= 0) continue;
            var position = chord.Position;
            if (pairs.Count == 1)
            {
                var (target, startFret) = pairs[0];
                addedNotes.Add(StartNote(target.StringIndex, startFret, target.Fret, position, lead));
            }
            else
            {
                addedChords.Add(StartChord(arrangement, level, chord, pairs, lead));
            }

            chord.Position += lead;
            foreach (var cn in chord.ChordNotes) cn.Sustain = Shorten(cn.Sustain, lead);
            foreach (var shape in level.HandShapes.Where(h => h.Position == position && h.EndPosition > position + lead))
                shape.Position = position + lead;
        }

        foreach (var note in addedNotes) level.Notes.Add(note);
        foreach (var chord in addedChords) level.Chords.Add(chord);
        if (addedNotes.Count > 0) SortByPosition(level.Notes, n => n.Position);
        if (addedChords.Count > 0)
        {
            SortByPosition(level.Chords, c => c.Position);
            SortByPosition(level.HandShapes, h => h.Position);
        }
    }

    /// <summary>
    ///     The sounds as they are heard and as the 3D preview shows them: each slide-in becomes a short start note that
    ///     slides into a copy of the marked sound, moved back by the start's length, as in Rocksmith. Unlike
    ///     <see cref="ApplyInPlace" /> it never touches the chart: the given lists come back as they are when nothing is
    ///     marked, and otherwise new lists hold the unmarked sounds themselves and copies of the marked ones. A chord's
    ///     sliding strings start as single notes (no chord shape is made), and a hand shape that starts on a marked
    ///     chord is copied to start where the chord now does. The start frets follow <paramref name="anchors" /> as the
    ///     export does (<see cref="StartFret(IGuitarSound, FractionalPosition, FractionalPosition, IList{FretAnchor}, int, int)" />).
    /// </summary>
    public static SoundingLevel Sounding(IList<GuitarNote> notes, IList<Chord> chords, IList<HandShape> handShapes,
        int capo, int fretDistance = DefaultFretDistance, IList<FretAnchor>? anchors = null)
    {
        if (!notes.Any(n => n.SlideIn != SlideInDirection.None)
            && !chords.Any(c => c.ChordNotes.Any(cn => cn.SlideIn != SlideInDirection.None)))
        {
            return new SoundingLevel(notes, chords, handShapes);
        }

        var drawnAs = new Dictionary<object, object[]>(ReferenceEqualityComparer.Instance);
        var outNotes = new List<GuitarNote>(notes.Count + 8);
        foreach (var note in notes)
        {
            var written = note.SlideIn == SlideInDirection.None
                ? FractionalPosition.Zero
                : LeadLength(Written(note.NotationDuration, note.Sustain));
            var start = StartFret(note, note.Position, note.Position + written, anchors, fretDistance, capo);
            var lead = start is null ? FractionalPosition.Zero : written;
            if (start is not { } startFret || lead.CompareTo(FractionalPosition.Zero) <= 0)
            {
                outNotes.Add(note);
                continue;
            }

            var startNote = StartNote(note.StringIndex, startFret, note.Fret, note.Position, lead);
            outNotes.Add(startNote);
            var moved = note.Clone();
            moved.SlideIn = SlideInDirection.None;
            moved.SlideInFret = null;
            moved.Position += lead;
            moved.Sustain = Shorten(note.Sustain, lead);
            outNotes.Add(moved);
            drawnAs[note] = [startNote, moved];
        }

        var outChords = new List<Chord>(chords.Count);
        var movedShapes = new List<(FractionalPosition At, FractionalPosition Lead)>();
        foreach (var chord in chords)
        {
            var written = chord.ChordNotes.Any(cn => cn.SlideIn != SlideInDirection.None)
                ? LeadLength(Written(chord.NotationDuration, chord.GetMaxSustain()))
                : FractionalPosition.Zero;
            var starts = chord.ChordNotes
                .Select(cn => (Note: cn, Start: StartFret(cn, chord.Position, chord.Position + written, anchors, fretDistance, capo)))
                .Where(p => p.Start is not null).ToList();
            var lead = starts.Count == 0 ? FractionalPosition.Zero : written;
            if (lead.CompareTo(FractionalPosition.Zero) <= 0)
            {
                outChords.Add(chord);
                continue;
            }

            var drawn = new List<object>(starts.Count + 1);
            foreach (var (cn, start) in starts)
            {
                var startNote = StartNote(cn.StringIndex, start!.Value, cn.Fret, chord.Position, lead);
                outNotes.Add(startNote);
                drawn.Add(startNote);
            }

            var moved = chord.Clone();
            moved.Position += lead;
            foreach (var cn in moved.ChordNotes)
            {
                cn.SlideIn = SlideInDirection.None;
                cn.SlideInFret = null;
                cn.Sustain = Shorten(cn.Sustain, lead);
            }

            outChords.Add(moved);
            drawn.Add(moved);
            drawnAs[chord] = [.. drawn];
            movedShapes.Add((chord.Position, lead));
        }

        var outShapes = handShapes;
        if (movedShapes.Count > 0)
        {
            var shapes = new List<HandShape>(handShapes.Count);
            foreach (var shape in handShapes)
            {
                var drawnShape = MovedShape(shape, movedShapes);
                if (!ReferenceEquals(drawnShape, shape)) drawnAs[shape] = [drawnShape];
                shapes.Add(drawnShape);
            }

            outShapes = [.. shapes.OrderBy(h => h.Position)];
        }

        return new SoundingLevel([.. outNotes.OrderBy(n => n.Position)], [.. outChords.OrderBy(c => c.Position)], outShapes,
            drawnAs);
    }

    private static HandShape MovedShape(HandShape shape, List<(FractionalPosition At, FractionalPosition Lead)> moves)
    {
        foreach (var (at, lead) in moves)
        {
            if (shape.Position != at || shape.EndPosition <= at + lead) continue;
            var copy = shape.Clone();
            copy.Position = at + lead;
            return copy;
        }

        return shape;
    }

    private static GuitarNote StartNote(int stringIndex, int startFret, int targetFret, FractionalPosition position,
        FractionalPosition lead)
    {
        return new GuitarNote
        {
            Position = position,
            Sustain = lead,
            StringIndex = stringIndex,
            Fret = startFret,
            SlideTo = targetFret,
            LinkNext = true,
            NotationDuration = LeadIn
        };
    }

    private static Chord StartChord(Arrangement arrangement, ChartLevel level, Chord target,
        List<(ChordNote Target, int StartFret)> pairs, FractionalPosition lead)
    {
        var frets = pairs.ToDictionary(p => p.Target.StringIndex, p => p.StartFret);
        // A sliding finger stays on its string, so the start shape is fingered like the chord it slides into.
        var targetTemplate = arrangement.FindChordTemplate(target.TemplateId);
        var fingers = targetTemplate == null
            ? []
            : frets.Keys.Where(targetTemplate.Fingers.ContainsKey).ToDictionary(s => s, s => targetTemplate.Fingers[s]);
        var template = arrangement.ChordTemplates.FirstOrDefault(t =>
            !t.IsArpeggio && t.HasFrets(frets) && MapEquality.SameEntries(t.Fingers, fingers));
        if (template == null)
        {
            template = new ChordTemplate
            {
                Id = arrangement.ChordTemplates.Count == 0 ? 0 : arrangement.ChordTemplates.Max(t => t.Id) + 1,
                Frets = frets,
                Fingers = fingers
            };
            arrangement.ChordTemplates.Add(template);
        }

        var start = new Chord { Position = target.Position, TemplateId = template.Id, NotationDuration = LeadIn };
        foreach (var (note, startFret) in pairs)
        {
            start.ChordNotes.Add(new ChordNote
            {
                StringIndex = note.StringIndex,
                Fret = startFret,
                Sustain = lead,
                SlideTo = note.Fret,
                LinkNext = true
            });
        }

        level.HandShapes.Add(new HandShape { Position = target.Position, EndPosition = target.Position + lead, TemplateId = template.Id });
        return start;
    }

    private static void SortByPosition<T>(IList<T> items, Func<T, FractionalPosition> position)
    {
        var sorted = items.OrderBy(position).ToList();
        for (var i = 0; i < sorted.Count; i++) items[i] = sorted[i];
    }
}

/// <summary>
///     A level's sounds and hand shapes as <see cref="RocksmithSlideIns.Sounding" /> returns them. <see cref="DrawnAs" />
///     maps each chart note, chord or hand shape that was replaced to what stands in for it (its start note and its
///     moved copy), so a view can highlight the stand-ins when the chart's own item is selected. It is null when
///     nothing was replaced.
/// </summary>
public sealed record SoundingLevel(
    IList<GuitarNote> Notes,
    IList<Chord> Chords,
    IList<HandShape> HandShapes,
    IReadOnlyDictionary<object, object[]>? DrawnAs = null)
{
    /// <summary>
    ///     The selection as it is drawn: the given lists when nothing was replaced, otherwise the selected items plus
    ///     every stand-in of a selected item, sorted into notes, chords and hand shapes (a chord's start notes are notes).
    /// </summary>
    public (IReadOnlyList<GuitarNote> Notes, IReadOnlyList<Chord> Chords, IReadOnlyList<HandShape> HandShapes) Selection(
        IReadOnlyList<GuitarNote> notes, IReadOnlyList<Chord> chords, IReadOnlyList<HandShape> handShapes)
    {
        if (DrawnAs is not { Count: > 0 } drawnAs) return (notes, chords, handShapes);
        // Indexed reads: the 3D preview calls this off the UI thread, as it reads the selection everywhere else.
        var outNotes = new List<GuitarNote>(notes.Count + 2);
        var outChords = new List<Chord>(chords.Count + 1);
        var outShapes = new List<HandShape>(handShapes.Count + 1);

        void AddDrawn(object item)
        {
            if (!drawnAs.TryGetValue(item, out var drawn)) return;
            foreach (var standIn in drawn)
            {
                if (standIn is GuitarNote note) outNotes.Add(note);
                else if (standIn is Chord chord) outChords.Add(chord);
                else if (standIn is HandShape shape) outShapes.Add(shape);
            }
        }

        for (var i = 0; i < notes.Count; i++)
        {
            outNotes.Add(notes[i]);
            AddDrawn(notes[i]);
        }

        for (var i = 0; i < chords.Count; i++)
        {
            outChords.Add(chords[i]);
            AddDrawn(chords[i]);
        }

        for (var i = 0; i < handShapes.Count; i++)
        {
            outShapes.Add(handShapes[i]);
            AddDrawn(handShapes[i]);
        }
        return (outNotes, outChords, outShapes);
    }
}
