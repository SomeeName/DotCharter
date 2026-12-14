namespace DotCharter.Services.Editing.Validation.Rules;

/// <summary>
///     D123: a pitched slide, on a single note or a chord, ends on another fret while the FHP in force at its end is on
///     the same fret as at its start. The slide moved the hand and the chart says it did not, so the game shows the
///     wrong finger from there on. The range check (L05) misses it when the slide ends inside the old FHP's span. What
///     counts as such a slide, and the fix, are <see cref="SlideHandShift" />.
/// </summary>
public sealed class SlideHandShiftRule : IArrangementRule
{
    public void Validate(ArrangementValidationContext context, ICollection<ArrangementIssue> issues)
    {
        var beats = context.Beats;
        foreach (var level in context.Arrangement.Levels)
        {
            if (level.Anchors.Count == 0) continue;
            FretAnchor? Active(FractionalPosition at) => context.ActiveAnchor(level, at);

            foreach (var note in level.Notes)
            {
                if (SlideHandShift.Of(note) is not { } slide || SlideHandShift.Unshifted(level, slide, Active) is not { } anchor) continue;
                issues.Add(ArrangementIssues.Make(ArrangementIssueType.PitchedSlideWithoutFhpShift,
                    "Validation_PitchedSlideWithoutFhpShift", note.Position.GetPositionMs(beats), note: note, anchor: anchor,
                    stringIndex: note.StringIndex, args: [slide.From, slide.To, anchor.Fret]));
            }

            foreach (var chord in level.Chords)
            {
                if (SlideHandShift.Of(chord) is not { } slide || SlideHandShift.Unshifted(level, slide, Active) is not { } anchor) continue;
                issues.Add(ArrangementIssues.Make(ArrangementIssueType.PitchedSlideWithoutFhpShift,
                    "Validation_PitchedSlideWithoutFhpShift", chord.Position.GetPositionMs(beats), chord: chord, anchor: anchor,
                    args: [slide.From, slide.To, anchor.Fret]));
            }
        }
    }
}
