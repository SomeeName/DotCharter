using DotCharter.Services.Editing.Improvement;
using DotCharter.Services.State;
using Codes = DotCharter.Services.Editing.Proposals.ChartProposalRejectionCodes;

namespace DotCharter.Services.Editing.Proposals;

/// <summary>
///     The <see cref="SquashLevelsStep" /> on the allow-list: Tools > Squash levels (<see cref="LevelSquashService.TrySquash" />)
///     on a copy, with the chord templates only the dropped levels played removed in the same step, as the menu does.
/// </summary>
internal sealed class SquashLevelsStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(SquashLevelsStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var squash = (SquashLevelsStep)step;
        if (FixStepPlan.Resolve(project, squash.Arrangement, out var refusal) is not { } arrangement) return refusal!;
        if (arrangement.Levels.Count <= 1) return ChartOperationStepPlan.Refused(Codes.NoChange, $"\"{arrangement.Name}\" has one level only");

        var after = ChartProjectCloner.Clone(project, retainIdentities: true);
        var target = after.Arrangements[squash.Arrangement.Index];
        var templates = LevelTemplateOrphans.Capture(target);
        var declared = target.ChordTemplates.ToList();
        if (!new LevelSquashService().TrySquash(target))
            return ChartOperationStepPlan.Refused(Codes.NoChange, $"the levels of \"{arrangement.Name}\" cannot be squashed further");

        foreach (var orphan in templates.Apply(target, declared)) ChordTemplateCollectionOps.RemoveInstance(target.ChordTemplates, orphan);
        return TempoMapStepPlan.Snapshot(project, after, arrangement.Levels.Count - 1);
    }
}

/// <summary>
///     The <see cref="CopyLevelStep" /> on the allow-list: the target level's notes, chords, anchors, hand shapes and mutes
///     become copies of the source level's (<see cref="ChartProjectCloner.CloneLevel" />); the target keeps its difficulty.
///     Chord templates only the old target played are removed in the same step, as a level operation in the menu does.
/// </summary>
internal sealed class CopyLevelStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(CopyLevelStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var copy = (CopyLevelStep)step;
        if (FixStepPlan.Resolve(project, copy.Arrangement, out var refusal) is not { } arrangement) return refusal!;
        var count = arrangement.Levels.Count;
        if (copy.FromLevel < 0 || copy.FromLevel >= count || copy.ToLevel < 0 || copy.ToLevel >= count)
            return ChartOperationStepPlan.Refused(Codes.StepFailed, $"\"{arrangement.Name}\" has levels 0 to {count - 1}");
        if (copy.FromLevel == copy.ToLevel) return ChartOperationStepPlan.Refused(Codes.NoChange, "a level cannot be copied onto itself");

        var after = ChartProjectCloner.Clone(project, retainIdentities: true);
        var target = after.Arrangements[copy.Arrangement.Index];
        var templates = LevelTemplateOrphans.Capture(target);
        var declared = target.ChordTemplates.ToList();
        // A detached copy, so the copied notes and chords get their own identities; the target level object stays.
        var source = ChartProjectCloner.CloneLevel(target.Levels[copy.FromLevel]);
        source.DifficultyIndex = target.Levels[copy.ToLevel].DifficultyIndex;
        ChartProjectRestorer.RestoreLevel(target.Levels[copy.ToLevel], source);
        foreach (var orphan in templates.Apply(target, declared)) ChordTemplateCollectionOps.RemoveInstance(target.ChordTemplates, orphan);
        return TempoMapStepPlan.Snapshot(project, after, 1);
    }
}
