using DotCharter.Services.Editing.Validation.Harmony;

namespace DotCharter.Services.Editing.Validation.Rules;

/// <summary>
///     D133, a hint: a single note outside the key the song (or its section) is in
///     (<see cref="SongHarmony.KeyAt" />), a likely wrong pitch. The bar's chords are the context: a note any guitar chord
///     in the bar holds is not flagged, nor is a passing or neighbor note on a weak beat, nor a note whose pitch moves, nor an ignored note. A trill's neighbor tone and a note of an arpeggiated triad count
///     like a passing note.
///     A bass note under a guitar chord is left to D132. Needs the project and a clear key estimate; without either,
///     nothing is judged.
/// </summary>
public sealed class NoteOutsideKeyRule : IArrangementRule
{
    public void Validate(ArrangementValidationContext context, ICollection<ArrangementIssue> issues)
    {
        var arrangement = context.Arrangement;
        if (arrangement.ArrangementType == ArrangementType.Vocal) return;
        if (SongHarmony.For(context) is not { } harmony) return;
        var bass = arrangement.ArrangementType == ArrangementType.Bass;
        foreach (var level in arrangement.Levels)
        {
            var line = new MelodicLine(arrangement, level);
            for (var i = 0; i < line.Count; i++)
            {
                var note = line.NoteAt(i);
                var at = note.Position.DoubleValue;
                if (harmony.KeyAt(at) is not { } key || key.Allows(line.MidiAt(i)) || MelodicLine.HasMovingPitch(note) || note.Ignore) continue;
                if (PitchClasses.Has(harmony.BarTones(note.Position), line.MidiAt(i)) || line.IsPassing(i, harmony) || line.IsNeighbor(i) || line.SpellsChord(i)) continue;
                if (bass && harmony.ChordAt(at) is not null) continue;
                issues.Add(ArrangementIssues.Note(ArrangementIssueType.NoteOutsideKey, note, note.GetTimeMs(context.Beats),
                    key.Minor ? "Validation_NoteOutsideMinorKey" : "Validation_NoteOutsideMajorKey",
                    args: [PitchClasses.Name(line.MidiAt(i)), PitchClasses.Name(key.Tonic)]));
            }
        }
    }
}
