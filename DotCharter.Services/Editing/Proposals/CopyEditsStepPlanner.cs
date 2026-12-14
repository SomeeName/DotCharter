using DotCharter.Services.Editing.ChordShapes;
using DotCharter.Services.Editing.Fingering;
using DotCharter.Services.Editing.Improvement;
using DotCharter.Services.Editing.Sync;
using DotCharter.Services.State;
using Codes = DotCharter.Services.Editing.Proposals.ChartProposalRejectionCodes;

namespace DotCharter.Services.Editing.Proposals;

/// <summary>
///     Whether a copy-edits step may pair two arrangements, as the step and the MCP <c>preview_sync</c> tool both ask.
///     Refused: vocals or an arrangement with no level, and a pair with no string tuned alike (a guitar and a bass), where
///     nothing could ever match. A different capo is allowed: the copy matches fretted notes and skips open strings.
/// </summary>
public static class CopyEditsCompatibility
{
    /// <summary>Why <paramref name="source" /> cannot copy its edits onto <paramref name="target" />, or null when it can.</summary>
    public static ChartProposalRejection? Check(Arrangement source, Arrangement target)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(target);
        foreach (var a in new[] { source, target })
        {
            if (a.ArrangementType == ArrangementType.Vocal || ChartLevels.Hardest(a) is null)
                return Mismatch($"\"{a.Name}\" has no notes to copy edits from or onto");
        }

        var strings = ArrangementStringMap.Between(source, target);
        for (var s = 0; s < source.StringCount; s++)
        {
            if (strings.TryMap(s, out _)) return null;
        }

        return Mismatch($"no string of \"{source.Name}\" is tuned like a string of \"{target.Name}\"");
    }

    /// <summary>
    ///     The step's kinds of edit and measure range as sync options, as the step, its footprint and <c>preview_sync</c>
    ///     read them; null when the measures are not in the song.
    /// </summary>
    public static ArrangementSyncOptions? OptionsOf(ChartProject project, CopyEditsStep step)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(step);
        return ArrangementSyncOptions.MeasureRange(project.Beats, step.FromMeasure, step.ToMeasure) is { } range
            ? new ArrangementSyncOptions(step.Features ?? ArrangementSyncFeatures.All, range.Start, range.End)
            : null;
    }

    private static ChartProposalRejection Mismatch(string reason) => new(Codes.ArrangementMismatch, reason);
}

/// <summary>
///     The <see cref="CopyEditsStep" /> on the allow-list: "Copy edits to another arrangement"
///     (<see cref="ArrangementSoundSync.Apply" />, with its pitch and rule passes, under the step's kinds of edit and measure
///     range, <see cref="ArrangementSyncOptions" />) run on a copy of the project, then the
///     target's easier levels made again from its hardest one, as the menu does (over a range only in the phrases it
///     touches, <see cref="PhraseLevelRebuild" />). The step's action writes the copy into the
///     project it was planned on (the tempo steps' project snapshot, <see cref="TempoMapStepPlan.Snapshot" />).
/// </summary>
internal sealed class CopyEditsStepPlanner(IChordNamingPolicy policy) : IChartOperationStepPlanner
{
    public Type StepType => typeof(CopyEditsStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var copy = (CopyEditsStep)step;
        if (copy.From.Resolve(project) is not { } source)
            return Unknown(copy.From);
        if (copy.To.Resolve(project) is not { } target)
            return Unknown(copy.To);
        if (ReferenceEquals(source, target))
            return ChartOperationStepPlan.Refused(Codes.StepFailed, "it copies an arrangement onto itself");
        if (CopyEditsCompatibility.Check(source, target) is { } mismatch)
            return new ChartOperationStepPlan(null, 0, mismatch);
        if (copy.Features == ArrangementSyncFeatures.None)
            return ChartOperationStepPlan.Refused(Codes.StepFailed, "it copies no kind of edit; pick at least one");
        if (CopyEditsCompatibility.OptionsOf(project, copy) is not { } options)
        {
            return ChartOperationStepPlan.Refused(Codes.StepFailed,
                $"measures {copy.FromMeasure} to {copy.ToMeasure} are not in 1 to {TempoMapStepPlan.MeasureStarts(project.Beats).Count}");
        }

        var after = ChartProjectCloner.Clone(project, retainIdentities: true);
        var afterTarget = after.Arrangements[copy.To.Index];
        var levelCount = afterTarget.Levels.Count;
        var summary = ArrangementSoundSync.Apply(after.Arrangements[copy.From.Index], afterTarget, options);
        if (!summary.WouldChangeAnything)
        {
            return ChartOperationStepPlan.Refused(Codes.NoChange,
                $"nothing of \"{source.Name}\" carries over to \"{target.Name}\": they share {summary.SharedSounds} sound(s) and nothing there differs");
        }

        // The sync writes the hardest level; the easier ones are made from it and would be out of date, so they are made
        // again, over a range only in the phrases it touches.
        if (levelCount > 1 && !PhraseLevelRebuild.TryRebuild(new LevelGenerationService(policy), afterTarget, levelCount, after.Beats,
                ArrangementFingeringStyle.OfSong(project, target), options.Start, options.End))
        {
            return ChartOperationStepPlan.Refused(Codes.StepFailed,
                $"the {levelCount - 1} easier level(s) of \"{target.Name}\" could not be made again from its hardest one");
        }

        var changes = summary.SoundsChanged + summary.HandShapes + summary.Anchors + summary.Templates + summary.RuleFingerings +
                      summary.RuleHandShapes + summary.RuleAnchors;
        var snapshot = TempoMapStepPlan.Snapshot(project, after, Math.Max(1, changes));
        return snapshot with { Action = new CopyEditsAction(snapshot.Action!) };
    }

    private static ChartOperationStepPlan Unknown(ChartArrangementTarget target) =>
        ChartOperationStepPlan.Refused(Codes.UnknownArrangement, $"there is no arrangement {target.Index} named \"{target.Name}\"");

    /// <summary>The project snapshot of a copy-edits step, under the menu's own link policy.</summary>
    private sealed class CopyEditsAction(IChartAction snapshot) : IChartAction, ILinkPolicyAction
    {
        /// <summary>A whole-chart tool like the menu's sync (a project snapshot): linked copies that end up different are unlinked.</summary>
        public LinkPolicy LinkPolicy => LinkPolicy.UnlinkOnDivergence;

        public long EstimatedBytes => snapshot.EstimatedBytes;

        public void Execute() => snapshot.Execute();

        public void Undo() => snapshot.Undo();
    }
}
