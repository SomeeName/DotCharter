using DotCharter.Core.Linking;
using DotCharter.Services.Editing.HandShapes;

namespace DotCharter.Services.Editing.Validation.Rules;

/// <summary>
///     D15: a hand shape that runs right up to the next attacked note or chord. The gaps, what
///     counts as an attack are <see cref="HandShapeGap" />'s, which Tools ▸
///     Improve Chart trims to as well, so the pass never leaves a shape this reports.
///     <para>
///         Notes inside the shape never count, and the LAST shape of a level (by position) is
///         exempt, whatever follows it. Judged per level, reported once per shape end across
///         levels, on the shape of the level with the greatest <c>DifficultyIndex</c> (RS XML keeps
///         the file's level order, and the Issues tab hides easier levels by default).
///     </para>
///     <para>
///         The gap is the user's minimum note distance setting, nothing more (read on every run);
///         without a configuration service it is <see cref="SpacingGap.AppDefault" />. The message
///         names the setting (<see cref="MinNoteDistanceText" />), and the finding's fix
///         (<c>ChartSpacingFix</c>) reads it back from there, so it trims to exactly this gap.
///     </para>
/// </summary>
public sealed class HandShapeGapRule : IArrangementRule
{
    private const string ShortKey = "Validation_HandShapeGap";

    private readonly IConfigurationService? _config;

    public HandShapeGapRule()
    {
    }

    public HandShapeGapRule(IConfigurationService config) => _config = config;

    public void Validate(ArrangementValidationContext context, ICollection<ArrangementIssue> issues)
    {
        var spacing = _config == null ? SpacingGap.AppDefault : ChartSpacingEnforcer.SpacingGapOf(_config.LoadAppConfig());
        SortedDictionary<FractionalPosition, (HandShape Shape, int Difficulty)>? found = null;

        foreach (var level in context.Arrangement.Levels)
        {
            if (level.HandShapes.Count < 2) continue;
            var gaps = HandShapeGap.For(level, context.Beats, spacing);
            var lastStart = level.HandShapes.Max(s => s.Position);
            foreach (var shape in level.HandShapes)
            {
                if (shape.Position == lastStart || !gaps.IsTooClose(shape)) continue;
                found ??= [];
                if (found.TryGetValue(shape.EndPosition, out var seen) && seen.Difficulty > level.DifficultyIndex)
                    continue;
                found[shape.EndPosition] = (shape, level.DifficultyIndex);
            }
        }

        if (found == null) return;

        var setting = MinNoteDistanceText.Of(spacing);
        foreach (var (end, (shape, _)) in found)
        {
            issues.Add(ArrangementIssues.Make(ArrangementIssueType.HandShapeGap, ShortKey,
                end.GetPositionMs(context.Beats), handShape: shape, args: [setting]));
        }
    }
}
