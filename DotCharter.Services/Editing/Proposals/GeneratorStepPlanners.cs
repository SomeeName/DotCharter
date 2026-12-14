using DotCharter.Services.Editing.ChordShapes;
using DotCharter.Services.Editing.Fingering;
using DotCharter.Services.Editing.Maintenance;
using DotCharter.Services.State;
using Codes = DotCharter.Services.Editing.Proposals.ChartProposalRejectionCodes;

namespace DotCharter.Services.Editing.Proposals;

/// <summary>
///     The <see cref="FixFindingStep" /> on the allow-list: the quality report is built on the project as it stands, the
///     finding the step names is found the way <c>get_findings</c> lists it, and its Fix is planned by
///     <see cref="IssueFixPlanner" />, the code the Issues tab runs.
/// </summary>
internal sealed class FixFindingStepPlanner(IChordNamingPolicy policy) : IChartOperationStepPlanner
{
    public Type StepType => typeof(FixFindingStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var fix = (FixFindingStep)step;
        if (string.IsNullOrWhiteSpace(fix.Code) || !double.IsFinite(fix.Ms) || fix.Findings is null)
            return ChartOperationStepPlan.Refused(Codes.Malformed, "the step names no finding code or no time");
        if (FixStepPlan.Resolve(project, fix.Arrangement, out var refusal) is not { } arrangement) return refusal!;

        var found = FindingLookup.Find(fix.Findings, project, arrangement, fix.Code, fix.Ms, fix.Level);
        var where = FindingLookup.Where(arrangement, fix.Code, fix.Ms);
        if (found.Count == 0) return ChartOperationStepPlan.Refused(Codes.StepFailed, $"there is no finding {where}");

        foreach (var finding in found)
        {
            var level = finding.Level ?? ChartLevels.Hardest(arrangement);
            var action = fix.Alternative
                ? IssueFixPlanner.Alternative(policy, finding.Rule!, arrangement, level, project.Beats)
                : IssueFixPlanner.Default(policy, finding.Rule!, arrangement, level, project.Beats, project);
            if (action is not null) return new ChartOperationStepPlan(action, 1, null);
        }

        return ChartOperationStepPlan.Refused(Codes.StepFailed, fix.Alternative
            ? $"the finding {where} has no second fix (only a re-fingering, or an I20 hand-shape trim, offers an anchor fix beside it)"
            : $"the Issues tab offers no fix for the finding {where}");
    }
}

/// <summary>
///     The <see cref="FixAllStep" /> on the allow-list: the report is built once, then each finding of the code in the range
///     gets its Fix in time order, each one run before the next is planned (and all undone again, as the registry does), so
///     a later fix sees what the earlier ones changed. A finding an earlier fix already cleared plans nothing and is skipped.
/// </summary>
internal sealed class FixAllStepPlanner(IChordNamingPolicy policy) : IChartOperationStepPlanner
{
    public Type StepType => typeof(FixAllStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var fix = (FixAllStep)step;
        if (string.IsNullOrWhiteSpace(fix.Code) || fix.Findings is null || (fix.From is { } f && fix.To is { } t && t < f))
            return ChartOperationStepPlan.Refused(Codes.Malformed, "the step names no finding code, or its range ends before it starts");
        if (FixStepPlan.Resolve(project, fix.Arrangement, out var refusal) is not { } arrangement) return refusal!;

        var fromMs = fix.From?.GetPositionMs(project.Beats) ?? double.NegativeInfinity;
        var toMs = fix.To?.GetPositionMs(project.Beats) ?? double.PositiveInfinity;
        var found = fix.Findings.Build(project).Findings
            .Where(q => ReferenceEquals(q.Arrangement, arrangement) && q.Rule is not null
                        && string.Equals(q.Code, fix.Code, StringComparison.OrdinalIgnoreCase)
                        && q.TimeMs is { } ms && ms >= fromMs && ms < toMs)
            .OrderBy(q => q.TimeMs)
            .ToList();
        // No such finding is nothing to do, not a failure: the answer is no-change.
        if (found.Count == 0) return ChartOperationStepPlan.Refused(Codes.NoChange, $"there is no finding {fix.Code} there in \"{arrangement.Name}\"; nothing to fix");

        var done = new List<IChartAction>();
        try
        {
            foreach (var finding in found)
            {
                var level = finding.Level ?? ChartLevels.Hardest(arrangement);
                if (IssueFixPlanner.Default(policy, finding.Rule!, arrangement, level, project.Beats, project) is not { } action) continue;
                action.Execute();
                done.Add(action);
            }
        }
        finally
        {
            for (var i = done.Count - 1; i >= 0; i--) done[i].Undo();
        }

        return done.Count == 0
            ? ChartOperationStepPlan.Refused(Codes.StepFailed, $"the Issues tab offers no fix for any of the {found.Count} findings {fix.Code} there")
            : new ChartOperationStepPlan(new CompositeAction(done), done.Count, null);
    }
}

/// <summary>
///     The <see cref="GenerateFingeringsStep" /> on the allow-list: the panel's Generate fingerings
///     (<see cref="ChordTemplateFingeringBackfill.Plan" />), under its <see cref="LinkPolicy.ShareFirstChanged" />.
/// </summary>
internal sealed class GenerateFingeringsStepPlanner(IChordNamingPolicy policy) : IChartOperationStepPlanner
{
    public Type StepType => typeof(GenerateFingeringsStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var generate = (GenerateFingeringsStep)step;
        if (FixStepPlan.Resolve(project, generate.Arrangement, out var refusal) is not { } arrangement) return refusal!;

        var naming = ChordNamingOptions.For(generate.NamingStyle, arrangement, project.Chart);
        var actions = ChordTemplateFingeringBackfill.Plan(policy, arrangement, new FingeringGenerationService(), null, project, naming);
        return actions.Count == 0
            ? ChartOperationStepPlan.Refused(Codes.NoChange, $"every chord template of \"{arrangement.Name}\" is already fingered and named")
            : new ChartOperationStepPlan(
                new CompositeAction(actions) { LabelKey = "History_GenerateFingerings", LinkPolicyOverride = LinkPolicy.ShareFirstChanged },
                actions.Count, null);
    }
}

/// <summary>
///     The <see cref="GenerateFhpRangeStep" /> on the allow-list: Generate FHP for a selection
///     (<see cref="FhpGenerationCommands.PlanRange" />) over the span the span's sounds cover, as if all of them were selected.
/// </summary>
internal sealed class GenerateFhpRangeStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(GenerateFhpRangeStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var span = ((GenerateFhpRangeStep)step).Span;
        if (ChordStepPlan.Resolve(project, span, out var refusal) is not var (arrangement, level)) return refusal!;

        // The selection's range (FhpGenerationCommands.GetSelectedSoundRange): the first sound's start to the last one's end.
        var notes = ChordStepPlan.Notes(level, span);
        var chords = level.Chords.Where(c => ChordStepPlan.In(span, c.Position)).ToList();
        if (notes.Count == 0 && chords.Count == 0) return ChordStepPlan.Nothing(span, "no note or chord");
        var starts = notes.Select(n => n.Position).Concat(chords.Select(c => c.Position)).ToList();
        var ends = notes.Select(n => n.EndPosition).Concat(chords.Select(c => c.EndPosition)).ToList();
        var start = starts.Min();
        var end = FractionalPosition.Max(ends.Max(), start);

        return FhpGenerationCommands.PlanRange(arrangement, level, start, end, new FretAnchorGenerationService()) is var (action, generated, _)
            ? new ChartOperationStepPlan(action, generated.Count, null)
            : ChordStepPlan.Nothing(span, "no fretted sound to place a hand on");
    }
}

/// <summary>
///     The <see cref="DlcBuilderFixesStep" /> on the allow-list: Apply DLC Builder fixes
///     (<c>ExportFixMaintenance.ApplyDlcBuilderFixes</c>, the menu's own run) on a copy, written back as the menu's project snapshot.
/// </summary>
internal sealed class DlcBuilderFixesStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(DlcBuilderFixesStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var fix = (DlcBuilderFixesStep)step;
        if (fix.Steps is null || !double.IsFinite(fix.AudioLengthMs) || fix.AudioLengthMs < 0)
            return ChartOperationStepPlan.Refused(Codes.Malformed, "the step carries no settings or no usable audio length");
        if (FixStepPlan.Resolve(project, fix.Arrangement, out var refusal) is null) return refusal!;

        var after = ChartProjectCloner.Clone(project, retainIdentities: true);
        var audioLength = fix.AudioLengthMs > 0 ? fix.AudioLengthMs : (double?)null;
        var changed = ExportFixMaintenance.ApplyDlcBuilderFixes(after, [fix.Arrangement.Index], fix.Steps, audioLength);
        return changed == 0
            ? ChartOperationStepPlan.Refused(Codes.NoChange, $"DLC Builder's fixes find nothing to change in \"{fix.Arrangement.Name}\"")
            : TempoMapStepPlan.Snapshot(project, after, changed);
    }
}
