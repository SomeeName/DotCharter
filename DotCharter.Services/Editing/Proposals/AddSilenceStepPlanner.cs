using System.Globalization;
using DotCharter.Services.Editing.Maintenance;
using Codes = DotCharter.Services.Editing.Proposals.ChartProposalRejectionCodes;

namespace DotCharter.Services.Editing.Proposals;

/// <summary>
///     The <see cref="AddSilenceStep" /> on the allow-list. Planning writes no file: it moves a copy of the chart the way
///     Tempo map ▸ Add silence moves it (<see cref="SilenceSpliceTimeline" />), so the steps after it and the rule check see
///     the chart as it will be. The audio itself is padded only on Apply, by the menu's own command
///     (<see cref="ChartProposalHost.ApplyAsync" />). The seconds must lie in the menu's range, above 0 and at most
///     <see cref="AddSilenceStep.MaxSeconds" />.
/// </summary>
internal sealed class AddSilenceStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(AddSilenceStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var silence = (AddSilenceStep)step;
        if (!double.IsFinite(silence.Seconds) || silence.Seconds <= 0 || silence.Seconds > AddSilenceStep.MaxSeconds)
        {
            return ChartOperationStepPlan.Refused(Codes.SilenceRange,
                $"{silence.Seconds.ToString("0.###", CultureInfo.InvariantCulture)} s is outside the range of Add silence, " +
                $"above 0 and at most {AddSilenceStep.MaxSeconds:0} s");
        }

        var after = ChartProjectCloner.Clone(project, retainIdentities: true);
        if (silence.AtStart) SilenceSpliceTimeline.ShiftForLeadingSilence(after, silence.Seconds * 1000.0);
        // The audio and its stems always change, even when the chart does not move (silence at the end).
        var plan = TempoMapStepPlan.Snapshot(project, after, 1);
        var shiftMs = silence.Seconds * 1000.0;
        return silence.AtStart ? plan with { MapMs = ms => ms + shiftMs } : plan;
    }
}
