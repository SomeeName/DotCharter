namespace DotCharter.Services.Editing.Validation.Rules;

/// <summary>
///     D124: several single notes in a row on the ring finger and pinky while the lowest note the FHP governs is on
///     neither the index nor the middle finger, so the hand should sit lower on the passage's lowest note. What counts
///     and the fix are <see cref="FingerRuns" />.
/// </summary>
public sealed class FingerRunRule : IArrangementRule
{
    public void Validate(ArrangementValidationContext context, ICollection<ArrangementIssue> issues)
    {
        foreach (var level in context.Arrangement.Levels)
        {
            if (level.Anchors.Count == 0) continue;
            foreach (var run in FingerRuns.Find(level, level.Anchors))
            {
                issues.Add(ArrangementIssues.Make(ArrangementIssueType.FingerRunOffIndex, "Validation_FingerRunOffIndex",
                    run.First.Position.GetPositionMs(context.Beats), note: run.First, anchor: run.Anchor,
                    stringIndex: run.First.StringIndex, args: [run.Length, run.Anchor.Fret, run.Lowest]));
            }
        }
    }
}
