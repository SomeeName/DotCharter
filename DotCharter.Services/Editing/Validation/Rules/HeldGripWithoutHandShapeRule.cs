using DotCharter.Services.Editing.HandShapes;

namespace DotCharter.Services.Editing.Validation.Rules;

/// <summary>
///     I50, a hint: single notes that form one held grip with no hand shape over them. What counts is
///     <see cref="HeldGripHandShapes" />, which is the hand-shape suggester read with a lower bar, so this and the
///     suggested bars on the highway agree. The charter can ignore it: not every grip needs a bar.
/// </summary>
public sealed class HeldGripWithoutHandShapeRule : IArrangementRule
{
    public void Validate(ArrangementValidationContext context, ICollection<ArrangementIssue> issues)
    {
        foreach (var level in context.Arrangement.Levels)
        {
            foreach (var run in HeldGripHandShapes.Find(context.Arrangement, level))
            {
                if (HeldGripHandShapes.FirstNote(level, run) is not { } note) continue;
                issues.Add(ArrangementIssues.Note(ArrangementIssueType.HeldGripWithoutHandShape, note,
                    note.Position.GetPositionMs(context.Beats), "Validation_HeldGripWithoutHandShape",
                    args: [run.NoteCount, run.Frets.Count]));
            }
        }
    }
}
