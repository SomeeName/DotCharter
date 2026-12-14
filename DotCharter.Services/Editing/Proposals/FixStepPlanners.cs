using DotCharter.Services.Editing.ChordShapes;
using DotCharter.Services.Editing.Fingering;
using DotCharter.Services.Editing.Fixing;
using DotCharter.Services.Editing.HandShapes;
using DotCharter.Services.Editing.Improvement;
using DotCharter.Services.Editing.Maintenance;
using DotCharter.Services.Editing.Preparation;
using DotCharter.Services.Export.Validation;
using DotCharter.Services.State;
using Codes = DotCharter.Services.Editing.Proposals.ChartProposalRejectionCodes;

namespace DotCharter.Services.Editing.Proposals;

/// <summary>What the fix and generator steps share: the arrangement a step names, or its refusal.</summary>
internal static class FixStepPlan
{
    public static Arrangement? Resolve(ChartProject project, ChartArrangementTarget target, out ChartOperationStepPlan? refusal)
    {
        var arrangement = target.Resolve(project);
        refusal = arrangement is null
            ? ChartOperationStepPlan.Refused(Codes.UnknownArrangement, $"there is no arrangement {target.Index} named \"{target.Name}\"")
            : arrangement.ArrangementType == ArrangementType.Vocal || ChartLevels.Hardest(arrangement) is null
                ? ChartOperationStepPlan.Refused(Codes.StepFailed, $"\"{target.Name}\" has no notes to work on")
                : null;
        return refusal is null ? arrangement : null;
    }

    /// <summary>
    ///     A generator's result written into the project as the menu's own whole-arrangement step does: a project snapshot
    ///     under <see cref="LinkPolicy.ShareFirstChanged" />, so the first linked copy it changed is written into the others.
    /// </summary>
    public static ChartOperationStepPlan Generated(ChartProject project, ChartProject after, int changes)
    {
        var snapshot = TempoMapStepPlan.Snapshot(project, after, changes);
        return snapshot with { Action = new CompositeAction([snapshot.Action!]) { LinkPolicyOverride = LinkPolicy.ShareFirstChanged } };
    }
}

/// <summary>
///     The <see cref="FixChartStep" /> on the allow-list: Tools ▸ Fix chart (<see cref="FixChartRunner" />, the same runner
///     the dialog's preview and Apply use, with the Issues tab's fixes when the step carries the checks) on a copy of the
///     project, written back as the menu's project snapshot
///     (<see cref="LinkPolicy.UnlinkOnDivergence" />).
/// </summary>
internal sealed class FixChartStepPlanner(IChordNamingPolicy policy) : IChartOperationStepPlanner
{
    public Type StepType => typeof(FixChartStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var fix = (FixChartStep)step;
        if (fix.Groups is not (FixChartGroups.Errors or FixChartGroups.Polish or FixChartGroups.Both))
            return ChartOperationStepPlan.Refused(Codes.Malformed, "the groups are errors, polish or both");
        if (fix.Config is null || !double.IsFinite(fix.AudioLengthMs) || fix.AudioLengthMs < 0)
            return ChartOperationStepPlan.Refused(Codes.Malformed, "the step carries no settings or no usable audio length");

        var after = ChartProjectCloner.Clone(project, retainIdentities: true);
        var findings = fix.Findings is { } reporter ? new FindingFixPass(reporter.Rules, policy) : null;
        var result = new FixChartRunner(new ArrangementAutoFixService(policy), new ChartImprovementService(), findings)
            .Run(after, fix.Groups, fix.Config, fix.AudioLengthMs);
        return result.Total == 0
            ? ChartOperationStepPlan.Refused(Codes.NoChange, "Fix chart finds nothing to change")
            : TempoMapStepPlan.Snapshot(project, after, result.Total);
    }
}

/// <summary>
///     The <see cref="ExportFixStep" /> on the allow-list: the export finding's Fix (<see cref="ExportFindingFixer" />) on a
///     copy of the project, written back as the project snapshot the export findings record
///     (<see cref="LinkPolicy.UnlinkOnDivergence" />).
/// </summary>
internal sealed class ExportFixStepPlanner(IChordNamingPolicy policy) : IChartOperationStepPlanner
{
    public Type StepType => typeof(ExportFixStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var fix = (ExportFixStep)step;
        if (fix.Fix is not (ExportFixKind.AutoFix or ExportFixKind.FillFhp or ExportFixKind.GenerateStructure))
            return ChartOperationStepPlan.Refused(Codes.Malformed, "the fix is autoFix, fillFhp or generateStructure");
        if (FixStepPlan.Resolve(project, fix.Arrangement, out var refusal) is null) return refusal!;

        var after = ChartProjectCloner.Clone(project, retainIdentities: true);
        var changes = new ExportFindingFixer(new ArrangementAutoFixService(policy), new FretAnchorGenerationService())
            .Fix(fix.Fix, after, after.Arrangements[fix.Arrangement.Index]);
        return changes == 0
            ? ChartOperationStepPlan.Refused(Codes.NoChange, $"the {fix.Fix} fix finds nothing to change in \"{fix.Arrangement.Name}\"")
            : TempoMapStepPlan.Snapshot(project, after, changes);
    }
}

/// <summary>
///     The <see cref="GenerateHandShapesStep" /> on the allow-list: Generate hand shapes (arrangement), the menu's own plan
///     and actions (<see cref="ArrangementHandShapeGenerator" />) under its <see cref="LinkPolicy.ShareFirstChanged" />.
/// </summary>
internal sealed class GenerateHandShapesStepPlanner(IChordNamingPolicy policy) : IChartOperationStepPlanner
{
    public Type StepType => typeof(GenerateHandShapesStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var generate = (GenerateHandShapesStep)step;
        if (FixStepPlan.Resolve(project, generate.Arrangement, out var refusal) is not { } arrangement) return refusal!;

        var plan = ArrangementHandShapeGenerator.Plan(policy, arrangement, ArrangementFingeringStyle.OfSong(project, arrangement));
        if (plan.IsEmpty)
            return ChartOperationStepPlan.Refused(Codes.NoChange, $"every chord of \"{arrangement.Name}\" is already in a hand shape");

        var actions = ArrangementHandShapeGenerator.BuildActions(policy, arrangement, plan);
        return new ChartOperationStepPlan(
            new CompositeAction(actions) { LabelKey = "History_GenerateHandShapes", LinkPolicyOverride = LinkPolicy.ShareFirstChanged },
            plan.HandShapeCount, null);
    }
}

/// <summary>
///     The <see cref="GenerateFhpStep" /> on the allow-list: Generate FHP for one arrangement, the menu's own action
///     (<see cref="FhpGenerationCommands.PlanArrangement" />).
/// </summary>
internal sealed class GenerateFhpStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(GenerateFhpStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var generate = (GenerateFhpStep)step;
        if (FixStepPlan.Resolve(project, generate.Arrangement, out var refusal) is not { } arrangement) return refusal!;

        var plan = FhpGenerationCommands.PlanArrangement(project.Arrangements, arrangement, new FretAnchorGenerationService(), null);
        return plan is { } p
            ? new ChartOperationStepPlan(p.Action, p.Generated, null)
            : ChartOperationStepPlan.Refused(Codes.NoChange, $"\"{arrangement.Name}\" has no fretted sound to place a hand on");
    }
}

/// <summary>
///     The <see cref="GenerateLevelsStep" /> on the allow-list: Generate levels (<see cref="LevelGenerationService.TryGenerate" />,
///     the dialog's generator, with its level owners and the templates it leaves unused, as the menu) on a copy, written
///     back as a snapshot under the menu's <see cref="LinkPolicy.ShareFirstChanged" />.
/// </summary>
internal sealed class GenerateLevelsStepPlanner(IChordNamingPolicy policy) : IChartOperationStepPlanner
{
    public Type StepType => typeof(GenerateLevelsStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var generate = (GenerateLevelsStep)step;
        if (generate.Levels is < GenerateLevelsStep.MinLevels or > GenerateLevelsStep.MaxLevels)
        {
            return ChartOperationStepPlan.Refused(Codes.Malformed,
                $"levels must be {GenerateLevelsStep.MinLevels} to {GenerateLevelsStep.MaxLevels}, as in the Generate levels dialog");
        }

        if (FixStepPlan.Resolve(project, generate.Arrangement, out var refusal) is not { } arrangement) return refusal!;

        var after = ChartProjectCloner.Clone(project, retainIdentities: true);
        var target = after.Arrangements[generate.Arrangement.Index];
        var owners = new GeneratedLevelOwners(target);
        var templates = LevelTemplateOrphans.Capture(target);
        var declared = target.ChordTemplates.ToList();
        if (!new LevelGenerationService(policy).TryGenerate(target, generate.Levels, after.Beats,
                songStyle: ArrangementFingeringStyle.OfSong(project, arrangement)))
        {
            return ChartOperationStepPlan.Refused(Codes.StepFailed, $"no levels could be made from the hardest level of \"{arrangement.Name}\"");
        }

        owners.Apply(target);
        // The templates the replaced levels played and the new ones do not are dropped, as the menu's level step does.
        foreach (var orphan in templates.Apply(target, declared)) ChordTemplateCollectionOps.RemoveInstance(target.ChordTemplates, orphan);
        return FixStepPlan.Generated(project, after, generate.Levels);
    }
}
