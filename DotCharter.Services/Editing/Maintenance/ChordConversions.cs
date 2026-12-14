using DotCharter.Services.Editing.ChordShapes;
using DotCharter.Services.Editing.Fingering;
using DotCharter.Services.State;

namespace DotCharter.Services.Editing.Maintenance;

/// <summary>
///     The planning half of the editor's chord conversions: notes to power chords, notes merged into chords, chords split
///     into notes. Each takes the sounds to convert instead of reading the selection and returns the action that has NOT
///     run yet, or null when nothing converts. <see cref="ChordConversionCommands" /> commits these from the selection,
///     and the chord steps of a proposal (<see cref="Proposals.ChordStepPlan" />) from a measure range, so both
///     write exactly the same edit.
/// </summary>
internal static class ChordConversions
{
    /// <summary>
    ///     Each onset of <paramref name="notes" /> becomes one power chord (two strings, or three when
    ///     <paramref name="big" />) rooted on its lowest convertible string; authored notes and a chord already there keep
    ///     their frets. The template is find-or-create through <see cref="ChordTemplateResolver" />.
    /// </summary>
    public static ChordConversion? PowerChords(IChordNamingPolicy policy, Arrangement arrangement, ChartLevel level, IEnumerable<GuitarNote> notes, bool big,
        ArrangementFingeringStyle songStyle)
    {
        var requiredStrings = big ? 3 : 2;
        var maxStringIndex = arrangement.StringCount - requiredStrings;
        var selectedNotes = notes
            .Where(n => level.Notes.Contains(n) && n.StringIndex >= 0 && n.StringIndex < arrangement.StringCount)
            .ToList();
        var newTemplates = new List<ChordTemplate>();
        var newChords = new List<Chord>();
        var notesToRemove = new List<GuitarNote>();
        var chordsToRemove = new List<Chord>();

        foreach (var group in selectedNotes.GroupBy(n => n.Position))
        {
            // One onset is one strum. The lowest convertible selected string
            // supplies the root; authored notes take precedence over generated
            // fifths/octaves, including notes already held in a chord here.
            var root = group.OrderBy(n => n.StringIndex)
                .Where(n => n.StringIndex <= maxStringIndex)
                .Select(n => (Note: n, Frets: PowerChordFrets.Build(arrangement, n.StringIndex, n.Fret, big)))
                .FirstOrDefault(candidate => candidate.Frets != null);
            if (root.Note == null || root.Frets == null) continue;
            var existing = level.Chords.Where(c => c.Position == group.Key).ToList();
            newChords.Add(PowerChord(policy, arrangement, group, root.Note, root.Frets, existing, newTemplates, songStyle));
            notesToRemove.AddRange(group);
            chordsToRemove.AddRange(existing);
        }

        if (newChords.Count == 0) return null;

        var actions = new List<IChartAction>();
        if (newTemplates.Count > 0)
            actions.Add(new AddChordTemplatesAction(arrangement.ChordTemplates, newTemplates));
        actions.Add(new RemoveNotesAction(level.Notes, notesToRemove));
        if (chordsToRemove.Count > 0)
            actions.Add(new RemoveChordsAction(level.Chords, chordsToRemove));
        actions.Add(new AddChordsAction(level.Chords, newChords));

        var composite = actions.Count == 1 ? actions[0] : new CompositeAction(actions) { LabelKey = "History_PowerChord" };
        return new ChordConversion(StrandedShapes.Wrap(arrangement, composite), newChords, notesToRemove.Count, newTemplates.Count);
    }

    private static Chord PowerChord(IChordNamingPolicy policy, Arrangement arrangement, IEnumerable<GuitarNote> group, GuitarNote note, Dictionary<int, int> frets,
        List<Chord> existing, List<ChordTemplate> newTemplates, ArrangementFingeringStyle songStyle)
    {
        var authored = new Dictionary<int, ChordNote>();
        foreach (var part in existing.SelectMany(c => c.ChordNotes))
            authored.TryAdd(part.StringIndex, part.Clone());
        foreach (var source in group)
            authored[source.StringIndex] = SoundConversion.ToChordNote(source);
        foreach (var (stringIndex, part) in authored)
            frets[stringIndex] = part.Fret;

        // Find-or-create goes through the ONE documented editing resolver. A
        // key of ChordTemplate.Equals (VALUE equality, NAME and FINGERS
        // included) never matched the shape the chart already declares as "A5"
        // with the charter's fingering, so converting a note minted a SECOND,
        // nameless, unfingered template at the identical frets. The key is
        // FRETS within one ARPEGGIO FLAVOUR, a power chord is always the PLAIN
        // one, and a minted template arrives charting-ready (suggested
        // fingering + name) with its id allocated by the resolver.
        var finalTemplate = ChordTemplateResolver.Resolve(
            policy, arrangement, frets, ArpeggioFlavour.Plain, null, newTemplates, songStyle);

        var chord = existing.FirstOrDefault()?.Clone() ?? new Chord { Position = note.Position, NotationDuration = note.NotationDuration };
        chord.TemplateId = finalTemplate.Id;
        chord.ChordNotes.Clear();
        foreach (var (s, f) in finalTemplate.Frets.OrderBy(kv => kv.Key))
        {
            if (authored.TryGetValue(s, out var part))
            {
                chord.ChordNotes.Add(part);
                continue;
            }

            chord.ChordNotes.Add(new ChordNote
            {
                StringIndex = s,
                Fret = f,
                Sustain = note.Sustain,
                Mute = note.Mute,
                Hopo = note.Hopo,
                BassPicking = note.BassPicking,
                LinkNext = note.LinkNext,
                Vibrato = note.Vibrato,
                Tremolo = note.Tremolo,
                LeftHandTap = note.LeftHandTap
            });
        }

        return chord;
    }

    /// <summary>
    ///     Notes of <paramref name="notes" /> sharing one position (two or more, distinct strings) become one chord. The
    ///     template is find-or-create through <see cref="ChordTemplateResolver" />, always the PLAIN arpeggio flavour; a new
    ///     template arrives charting-ready. Notes that do not form a chord stay.
    /// </summary>
    public static ChordConversion? MergeIntoChords(IChordNamingPolicy policy, Arrangement arrangement, ChartLevel level, IEnumerable<GuitarNote> notes,
        ArrangementFingeringStyle songStyle)
    {
        var groups = notes
            .Where(level.Notes.Contains)
            .GroupBy(n => n.Position)
            .Select(g => g.DistinctBy(n => n.StringIndex).ToList())
            .Where(g => g.Count >= 2)
            .ToList();
        if (groups.Count == 0) return null;

        var newTemplates = new List<ChordTemplate>();
        var newChords = new List<Chord>();
        var notesToRemove = new List<GuitarNote>();

        foreach (var group in groups)
        {
            var frets = group.ToDictionary(n => n.StringIndex, n => n.Fret);

            // Find-or-create goes through the ONE documented editing resolver. Its
            // key is FRETS within one ARPEGGIO FLAVOUR, and a flavour is BOTH flags:
            // asking `!t.Arpeggio` alone is TRUE for every DLC-Builder/EOF arpeggio
            // (those spell themselves ForceArpeggioInRs), so merging plain notes
            // would adopt an arpeggio template that merely shared their frets, and
            // the new chord would export with ChordMask.Arpeggio under an `-arp`
            // name. Merged single notes are always the PLAIN flavour.
            var template = ChordTemplateResolver.Resolve(
                policy, arrangement, frets, ArpeggioFlavour.Plain, null, newTemplates, songStyle);

            var chord = new Chord
            {
                Position = group[0].Position,
                TemplateId = template.Id
            };
            // The sheet hint survives only when the merged notes agree on it.
            var durations = group.Select(n => n.NotationDuration).Distinct().ToList();
            if (durations.Count == 1) chord.NotationDuration = durations[0];

            foreach (var note in group.OrderBy(n => n.StringIndex))
                chord.ChordNotes.Add(SoundConversion.ToChordNote(note));

            newChords.Add(chord);
            notesToRemove.AddRange(group);
        }

        var actions = new List<IChartAction>();
        if (newTemplates.Count > 0)
            actions.Add(new AddChordTemplatesAction(arrangement.ChordTemplates, newTemplates));
        actions.Add(new RemoveNotesAction(level.Notes, notesToRemove));
        actions.Add(new AddChordsAction(level.Chords, newChords));

        var composite = actions.Count == 1 ? actions[0] : new CompositeAction(actions) { LabelKey = "History_MergeIntoChords" };
        return new ChordConversion(composite, newChords, notesToRemove.Count, newTemplates.Count);
    }

    /// <summary>
    ///     The inverse of <see cref="MergeIntoChords" />: each chord of <paramref name="chords" /> (on the level, with notes)
    ///     is replaced by its notes, techniques, sustains and bends carried over. Hand shapes stay. Null when no chord
    ///     qualifies; <see cref="ChordSplit.Notes" /> counts the notes made.
    /// </summary>
    public static ChordSplit? SplitIntoNotes(ChartLevel level, IEnumerable<Chord> chords)
    {
        var selectedChords = chords.Where(c => level.Chords.Contains(c) && c.ChordNotes.Count > 0).ToList();
        if (selectedChords.Count == 0) return null;

        var newNotes = new List<GuitarNote>();
        foreach (var chord in selectedChords)
        {
            foreach (var cn in chord.ChordNotes)
            {
                var note = new GuitarNote
                {
                    Position = chord.Position,
                    StringIndex = cn.StringIndex,
                    Fret = cn.Fret,
                    GraceFret = cn.GraceFret, // the inverse of the merge above
                    Sustain = cn.Sustain,
                    Mute = cn.Mute,
                    Hopo = cn.Hopo,
                    BassPicking = cn.BassPicking,
                    LinkNext = cn.LinkNext,
                    Vibrato = cn.Vibrato,
                    Tremolo = cn.Tremolo,
                    LeftHandTap = cn.LeftHandTap,
                    Harmonic = cn.Harmonic,
                    SlideTo = cn.SlideTo,
                    UnpitchedSlide = cn.UnpitchedSlide,
                    PickScrape = cn.PickScrape,
                    NotationDuration = chord.NotationDuration
                };
                foreach (var bend in cn.BendValues) note.BendValues.Add(bend.Clone());
                newNotes.Add(note);
            }
        }

        var actions = new List<IChartAction>
        {
            new RemoveChordsAction(level.Chords, selectedChords),
            new AddNotesAction(level.Notes, newNotes)
        };
        return new ChordSplit(new CompositeAction(actions) { LabelKey = "History_SplitChords" }, selectedChords.Count, newNotes.Count);
    }
}

/// <summary>A planned conversion into chords: the action (not run), the chords it adds, the notes it removes, the templates it mints.</summary>
internal sealed record ChordConversion(IChartAction Action, IReadOnlyList<Chord> NewChords, int NotesRemoved, int NewTemplates);

/// <summary>A planned split: the action (not run), how many chords it splits and how many notes it makes.</summary>
internal sealed record ChordSplit(IChartAction Action, int Chords, int Notes);
