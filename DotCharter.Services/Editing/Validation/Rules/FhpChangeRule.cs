namespace DotCharter.Services.Editing.Validation.Rules;

/// <summary>
///     D125 to D127: FHP changes that do nothing for the hand, an FHP that only widens past what it holds (D125), an FHP
///     identical to the one just before it (D126), and a one-fret move straight back (D127). What counts and the fixes
///     are <see cref="FhpRedundancy" />. The charting rule D121 (any one-fret shift, <c>ChartingRulesRule</c>) leaves
///     the two shifts of a D127 bounce to this rule.
/// </summary>
public sealed class FhpChangeRule : IArrangementRule
{
    public void Validate(ArrangementValidationContext context, ICollection<ArrangementIssue> issues)
    {
        var phrases = context.PlayablePhrases.Select(p => p.Position).ToList();
        foreach (var level in context.Arrangement.Levels)
        {
            if (level.Anchors.Count < 2) continue;
            foreach (var finding in FhpRedundancy.Find(level, level.Anchors, phrases))
            {
                var anchor = finding.Anchor;
                var ms = anchor.Position.GetPositionMs(context.Beats);
                issues.Add(finding.Kind switch
                {
                    FhpRedundancy.Kind.WidthOnly => ArrangementIssues.Make(ArrangementIssueType.FhpWidthOnlyChange,
                        "Validation_FhpWidthOnlyChange", ms, anchor: anchor, args: [anchor.Fret, finding.Previous.Width, anchor.Width]),
                    FhpRedundancy.Kind.Repeat => ArrangementIssues.Make(ArrangementIssueType.FhpRepeated, "Validation_FhpRepeated",
                        ms, anchor: anchor, args: [anchor.Fret, anchor.Width]),
                    _ => ArrangementIssues.Make(ArrangementIssueType.FhpOneFretBounce, "Validation_FhpOneFretBounce", ms,
                        anchor: anchor, args: [finding.Previous.Fret, anchor.Fret])
                });
            }
        }
    }

    /// <summary>The positions of both shifts of every D127 bounce in <paramref name="level" />, for D121 to skip.</summary>
    internal static HashSet<FractionalPosition> BounceShifts(ArrangementValidationContext context, ChartLevel level)
    {
        var phrases = context.PlayablePhrases.Select(p => p.Position).ToList();
        return
        [
            .. FhpRedundancy.Find(level, level.Anchors, phrases).Where(f => f.Kind == FhpRedundancy.Kind.Bounce)
                .SelectMany(f => new[] { f.Anchor.Position, f.Back!.Position })
        ];
    }
}
