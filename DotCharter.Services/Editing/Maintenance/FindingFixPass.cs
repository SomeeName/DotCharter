using DotCharter.Services.Editing.ChordShapes;

namespace DotCharter.Services.Editing.Maintenance;

/// <summary>
///     The last part of Fix chart's Errors group: every finding the Issues tab can fix gets that fix
///     (<see cref="IssueFixPlanner.Default" />, so spots the import guessed, D110, stay for listening). Each
///     arrangement is checked once; its findings are fixed in time order, each planned on the chart as the earlier
///     fixes left it, so a finding an earlier fix already cleared plans nothing and is skipped. Nobody looks at each
///     fix here, so a fix that would raise a finding the arrangement did not have a moment before (say an anchor move
///     that puts a chord before it off its fingering) is undone and left for the Issues tab, where the charter sees it.
/// </summary>
public sealed class FindingFixPass(IArrangementValidationService validation, IChordNamingPolicy policy)
{
    /// <summary>The label the Fix chart preview counts these under.</summary>
    public const string Label = "findings fixed";

    /// <summary>Fixes the findings of every arrangement of <paramref name="project" /> in place; the number fixed.</summary>
    public int Run(ChartProject project, double audioLengthMs)
    {
        ArgumentNullException.ThrowIfNull(project);
        var fixedCount = 0;
        foreach (var arrangement in project.Arrangements)
        {
            double? audio = audioLengthMs > 0 ? audioLengthMs : null;
            var issues = validation.Validate(arrangement, project.Beats, audio, project);
            var known = Count(issues);
            foreach (var issue in issues.OrderBy(i => i.TimeMs ?? double.MaxValue).ToList())
            {
                var level = LevelOwning(arrangement, issue) ?? ChartLevels.Hardest(arrangement);
                if (IssueFixPlanner.Default(policy, issue, arrangement, level, project.Beats, project) is not { } action) continue;
                action.Execute();
                var now = Count(validation.Validate(arrangement, project.Beats, audio, project));
                if (now.Any(n => n.Value > known.GetValueOrDefault(n.Key)))
                {
                    action.Undo();
                    continue;
                }

                known = now;
                fixedCount++;
            }
        }

        return fixedCount;
    }

    // How many findings of each code sit at each whole millisecond.
    private static Dictionary<(ArrangementIssueType Type, long Ms), int> Count(IEnumerable<ArrangementIssue> issues)
    {
        var counts = new Dictionary<(ArrangementIssueType, long), int>();
        foreach (var issue in issues)
        {
            var key = (issue.Type, (long)Math.Round(issue.TimeMs ?? -1));
            counts[key] = counts.GetValueOrDefault(key) + 1;
        }

        return counts;
    }

    /// <summary>The level holding the finding's element, or null for an arrangement-wide finding.</summary>
    private static ChartLevel? LevelOwning(Arrangement arrangement, ArrangementIssue issue) =>
        arrangement.Levels.FirstOrDefault(level =>
            (issue.Note is { } note && level.Notes.Contains(note)) || (issue.Chord is { } chord && level.Chords.Contains(chord))
            || (issue.HandShape is { } shape && level.HandShapes.Contains(shape)) || (issue.Anchor is { } anchor && level.Anchors.Contains(anchor)));
}
