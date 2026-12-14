using System.Globalization;
using DotCharter.Services.Editing.Maintenance;
using DotCharter.Services.Editing.Tempo;
using DotCharter.Services.Editing.Tempo.Estimate;
using DotCharter.Services.Editing.Tempo.RecordingAlignment;
using DotCharter.Services.State;
using Codes = DotCharter.Services.Editing.Proposals.ChartProposalRejectionCodes;

namespace DotCharter.Services.Editing.Proposals;

/// <summary>
///     The <see cref="AlignBeatGridStep" /> on the allow-list: Tempo map ▸ Align beat grid to notes, whose Apply is the
///     whole-grid move of <see cref="MoveBeatGridStep" /> (<see cref="BeatGridShift.Apply" />). With no offset it takes the
///     dialog's own suggestion (<see cref="BeatGridOffsetEstimator" />, rounded to 0.1 ms as the dialog shows it).
/// </summary>
internal sealed class AlignBeatGridStepPlanner : IChartOperationStepPlanner
{
    private static readonly MoveBeatGridStepPlanner Move = new();

    public Type StepType => typeof(AlignBeatGridStep);

    /// <summary>The move the Align beat grid dialog suggests for <paramref name="project" />, or null when it has none.</summary>
    public static double? Suggestion(ChartProject project) =>
        project.Beats.Count >= 2 && BeatGridOffsetEstimator.Estimate(project) is { } estimate ? Math.Round(estimate.OffsetMs, 1) : null;

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        if (project.IsBeatMapLocked) return ChartOperationStepPlan.Refused(Codes.BeatMapLocked, "the beat map is locked");
        var offset = ((AlignBeatGridStep)step).OffsetMs ?? Suggestion(project);
        return offset is { } ms
            ? Move.Plan(project, new MoveBeatGridStep(ms, null))
            : ChartOperationStepPlan.Refused(Codes.NoEstimate,
                $"too few note onsets to suggest a move (at least {BeatGridOffsetEstimator.MinOnsets}); give offsetMs");
    }
}

/// <summary>
///     The <see cref="ApplyBpmEstimateStep" /> on the allow-list: Tempo map ▸ Estimate BPM ▸ Apply with the tempo the
///     client picked (<see cref="TempoEstimateApplier.Plan" /> and <see cref="TempoEstimateApplier.Settle" />, the dialog's
///     own halves, in the same <see cref="MutateBeatsAction" />).
/// </summary>
internal sealed class ApplyBpmEstimateStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(ApplyBpmEstimateStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var estimate = (ApplyBpmEstimateStep)step;
        if (!double.IsFinite(estimate.Bpm) || estimate.Bpm < TempoEstimate.LowestBpm || estimate.Bpm > TempoEstimate.HighestBpm)
        {
            return ChartOperationStepPlan.Refused(Codes.TempoRange,
                $"{estimate.Bpm.ToString(CultureInfo.InvariantCulture)} BPM is outside {TempoEstimate.LowestBpm:0} to {TempoEstimate.HighestBpm:0}");
        }

        if (!double.IsFinite(estimate.FromMs) || estimate.FromMs < 0)
            return ChartOperationStepPlan.Refused(Codes.Malformed, "fromMs must be 0 or more milliseconds");
        if (project.IsBeatMapLocked) return ChartOperationStepPlan.Refused(Codes.BeatMapLocked, "the beat map is locked");
        if (project.Beats.Count < 2) return ChartOperationStepPlan.Refused(Codes.StepFailed, "the chart has no beat grid");

        var plan = TempoEstimateApplier.Plan(new TempoService(), [.. project.Beats], estimate.Bpm, estimate.FromMs);
        if (plan is null) return ChartOperationStepPlan.Refused(Codes.StepFailed, "the tempo leaves no usable beat grid");

        var config = estimate.Config ?? new AppConfig();
        var action = new MutateBeatsAction(project.Beats, project.Beats.ToList(), plan, () => TempoEstimateApplier.Settle(project, config));
        // The notes keep their beats, so the findings the chart already had move with them.
        return action.HasEffect
            ? new ChartOperationStepPlan(action, 1, null)
            {
                MapMs = ChartGridTimeMap.Following(project.Beats, plan, ChartGridTimeMap.Same)
            }
            : ChartOperationStepPlan.Refused(Codes.NoChange, "the grid already runs at that tempo");
    }
}

/// <summary>
///     The <see cref="AlignToRecordingStep" /> on the allow-list: Tempo map ▸ Fit the tab's tempo to the recording ▸
///     Apply (<see cref="RecordingAlignmentService.PlanApply" />, the dialog's own plan) on an analysis the client read.
///     With no sections named it takes the ones the dialog ticks (<see cref="RecordingAlignmentSectionResult.SuggestApply" />).
/// </summary>
internal sealed class AlignToRecordingStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(AlignToRecordingStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var align = (AlignToRecordingStep)step;
        var sections = align.Proposal.Sections;
        var unknown = align.Sections?.Where(i => sections.All(s => s.Index != i)).ToList() ?? [];
        if (unknown.Count > 0)
            return ChartOperationStepPlan.Refused(Codes.Malformed, $"the analysis has no section {string.Join(", ", unknown)}");

        HashSet<int> chosen = [.. align.Sections ?? sections.Where(s => s.SuggestApply).Select(s => s.Index)];
        var (action, status) = RecordingAlignmentService.PlanApply(project, align.Proposal, chosen, align.Config ?? new AppConfig(),
            new BeatResyncService());
        return status switch
        {
            RecordingAlignmentApplyStatus.Applied => new ChartOperationStepPlan(action,
                RecordingAlignmentService.AcceptedSections(align.Proposal, chosen).Count, null)
            {
                MapMs = Following(project, align.Proposal, chosen)
            },
            RecordingAlignmentApplyStatus.Locked => ChartOperationStepPlan.Refused(Codes.BeatMapLocked, "the beat map is locked"),
            RecordingAlignmentApplyStatus.Stale => ChartOperationStepPlan.Refused(Codes.AlignmentStale,
                "the beat grid changed since the recording was analysed; read get_recording_alignment again"),
            RecordingAlignmentApplyStatus.NothingSelected => ChartOperationStepPlan.Refused(Codes.Malformed,
                "no chosen section has notes to align"),
            RecordingAlignmentApplyStatus.NoChange => ChartOperationStepPlan.Refused(Codes.NoChange, "the grid already sits on the recording"),
            _ => ChartOperationStepPlan.Refused(Codes.StepFailed, "the aligned grid would not run forward")
        };
    }

    /// <summary>
    ///     Where a chart time lands once the grid the apply writes (<see cref="RecordingAlignmentComposer.Compose" />, the same
    ///     grid it builds) is in: the notes keep their beats, so the findings the chart already had move with them.
    /// </summary>
    private static Func<double, double>? Following(ChartProject project, RecordingAlignmentProposal proposal, HashSet<int> chosen) =>
        RecordingAlignmentComposer.Compose(project.Beats, proposal.Plan, proposal.AlignedTimes,
            RecordingAlignmentService.AcceptedSections(proposal, chosen)) is { } after
            ? ChartGridTimeMap.Following(project.Beats, after, ChartGridTimeMap.Same)
            : null;
}

/// <summary>
///     The <see cref="LockBeatMapStep" /> on the allow-list: the flag Tempo map ▸ Lock beat map flips
///     (<see cref="TempoMapMaintenance.ToggleBeatMapLock" />), set to the value asked, as one undo step.
/// </summary>
internal sealed class LockBeatMapStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(LockBeatMapStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var locked = ((LockBeatMapStep)step).Locked;
        return project.IsBeatMapLocked == locked
            ? ChartOperationStepPlan.Refused(Codes.NoChange, locked ? "the beat map is already locked" : "the beat map is not locked")
            : new ChartOperationStepPlan(new BeatMapLockAction(project, locked), 1, null);
    }

    private sealed class BeatMapLockAction(ChartProject project, bool locked) : IChartAction, ILinkPolicyAction
    {
        /// <summary>A flag on the project: it cannot touch linked content.</summary>
        public LinkPolicy LinkPolicy => LinkPolicy.Retain;

        public void Execute() => project.IsBeatMapLocked = locked;

        public void Undo() => project.IsBeatMapLocked = !locked;
    }
}

/// <summary>
///     The <see cref="SetDefaultStartSilenceStep" /> on the allow-list: Tempo map ▸ Start &amp; end ▸ Default start silence
///     (<see cref="DefaultStartSilence.Write" />, the menu's own write), in the dialog's range of 0 to
///     <see cref="DefaultStartSilence.MaxSeconds" />. Undo puts the earlier setting back.
/// </summary>
internal sealed class SetDefaultStartSilenceStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(SetDefaultStartSilenceStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var silence = (SetDefaultStartSilenceStep)step;
        if (!double.IsFinite(silence.Seconds) || silence.Seconds < 0 || silence.Seconds > DefaultStartSilence.MaxSeconds)
        {
            return ChartOperationStepPlan.Refused(Codes.SilenceRange,
                $"{silence.Seconds.ToString("0.###", CultureInfo.InvariantCulture)} s is outside 0 to {DefaultStartSilence.MaxSeconds:0} s");
        }

        if (silence.Settings is not { } settings)
            return ChartOperationStepPlan.Refused(Codes.StepFailed, "the app's settings cannot be reached");
        var before = DefaultStartSilence.Read(settings);
        return before.Pad && Math.Abs(before.Seconds - silence.Seconds) < 1e-9
            ? ChartOperationStepPlan.Refused(Codes.NoChange, "new projects already start with that silence")
            : new ChartOperationStepPlan(new DefaultStartSilenceAction(settings, silence.Seconds, before), 1, null);
    }

    private sealed class DefaultStartSilenceAction(IConfigurationService settings, double seconds, (bool Pad, double Seconds) before)
        : IChartAction, ILinkPolicyAction
    {
        /// <summary>An app setting: it cannot touch linked content.</summary>
        public LinkPolicy LinkPolicy => LinkPolicy.Retain;

        public void Execute() => DefaultStartSilence.Write(settings, seconds);

        public void Undo() => DefaultStartSilence.Write(settings, before.Seconds, before.Pad);
    }
}
