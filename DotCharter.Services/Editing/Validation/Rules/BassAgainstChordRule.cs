using DotCharter.Services.Editing.Validation.Harmony;

namespace DotCharter.Services.Editing.Validation.Rules;

/// <summary>
///     D132, a hint: a bass note that is neither the root nor a tone of the chord the guitar plays at that moment
///     (<see cref="SongHarmony.ChordAt" />), often a transcription slip. A passing or neighbor note on a weak beat is left
///     alone (<see cref="MelodicLine.IsPassing" />), and so is a note whose pitch moves. Needs the project: without it, or
///     without a guitar part with chords, nothing is judged.
/// </summary>
public sealed class BassAgainstChordRule : IArrangementRule
{
    public void Validate(ArrangementValidationContext context, ICollection<ArrangementIssue> issues)
    {
        if (context.Arrangement.ArrangementType != ArrangementType.Bass) return;
        if (SongHarmony.For(context) is not { HasChords: true } harmony) return;
        foreach (var level in context.Arrangement.Levels)
        {
            var line = new MelodicLine(context.Arrangement, level);
            for (var i = 0; i < line.Count; i++)
            {
                var note = line.NoteAt(i);
                if (MelodicLine.HasMovingPitch(note) || harmony.ChordAt(note.Position.DoubleValue) is not { } chord) continue;
                if (PitchClasses.Has(chord.BassTones, line.MidiAt(i)) || line.IsPassing(i, harmony)) continue;
                issues.Add(ArrangementIssues.Note(ArrangementIssueType.BassNoteOffGuitarChord, note,
                    note.GetTimeMs(context.Beats), "Validation_BassNoteOffGuitarChord",
                    args: [PitchClasses.Name(line.MidiAt(i)), chord.Label, PitchClasses.Describe(chord.Tones)]));
            }
        }
    }
}
