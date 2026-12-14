using DotCharter.Services.Editing.ChordShapes;
using DotCharter.Services.State;

namespace DotCharter.Services.Editing.Proposals;

/// <summary>
///     The <see cref="SetStructureStep" /> on the allow-list: the add phrase and add section steps
///     (<see cref="StructureMarkerStepPlanner" />, the same plan) one row after the other, each planned on the chart the
///     rows before it leave, then all taken back. The one action holds the plans' own actions, so a redo writes the same
///     markers and the steps after it, planned on them, still find them.
/// </summary>
internal sealed class SetStructureStepPlanner(IChordNamingPolicy policy) : IChartOperationStepPlanner
{
    private readonly StructureMarkerStepPlanner _markers = new(typeof(StructureMarkerStep), policy);

    public Type StepType => typeof(SetStructureStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var set = (SetStructureStep)step;
        if (EventStepPlan.Resolve(project, set.Arrangement, out var refusal) is not { } arrangement) return refusal!;
        if (set.Rows.Count == 0)
            return ChartOperationStepPlan.Refused(ChartProposalRejectionCodes.Malformed, "the step needs at least one row");

        var steps = new List<(StructureMarkerStep Step, string Label)>();
        if (set.Replace)
        {
            foreach (var marker in arrangement.EventPoints.OrderBy(e => e.Position))
            {
                if (!string.IsNullOrWhiteSpace(marker.Phrase)) steps.Add((new RemovePhraseStep(set.Arrangement, marker.Position, marker.Phrase.Trim()), "clearing"));
                if (!string.IsNullOrWhiteSpace(marker.Section)) steps.Add((new RemoveSectionStep(set.Arrangement, marker.Position, marker.Section.Trim()), "clearing"));
            }
        }

        for (var i = 0; i < set.Rows.Count; i++)
        {
            var row = set.Rows[i];
            var label = $"row {i + 1}";
            steps.Add((new AddPhraseStep(set.Arrangement, row.At, row.Name) { SplitHandShapes = set.SplitHandShapes }, label));
            if (!row.PhraseOnly) steps.Add((new AddSectionStep(set.Arrangement, row.At, row.Name), label));
        }

        var done = new List<IChartAction>();
        try
        {
            foreach (var (part, label) in steps)
            {
                var plan = _markers.Plan(project, part);
                if (plan.Action is not { } action)
                    return ChartOperationStepPlan.Refused(plan.Rejection!.Code, $"{label}: {plan.Rejection.Reason}");
                action.Execute();
                done.Add(action);
            }
        }
        finally
        {
            for (var i = done.Count - 1; i >= 0; i--) done[i].Undo();
        }

        return new ChartOperationStepPlan(new CompositeAction(done) { LabelKey = ChartSoundProposalApplier.HistoryLabelKey }, set.Rows.Count, null);
    }
}
