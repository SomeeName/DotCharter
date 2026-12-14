using DotCharter.Services.Editing.ChordShapes;
using Codes = DotCharter.Services.Editing.Proposals.ChartProposalRejectionCodes;

namespace DotCharter.Services.Editing.Proposals;

/// <summary>
///     The phrase and section steps (<see cref="StructureMarkerStep" />) on the allow-list: one structure change, checked
///     by <see cref="ChartStructureProposalValidator.TryChange" /> and written by <see cref="ChartStructureApplier" />,
///     the code a structure proposal runs. An added phrase gets its anchors from <see cref="ChartStructureGate.WithAnchors" />.
/// </summary>
internal sealed class StructureMarkerStepPlanner(Type stepType, IChordNamingPolicy policy) : IChartOperationStepPlanner
{
    public Type StepType => stepType;

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var marker = (StructureMarkerStep)step;
        if (EventStepPlan.Resolve(project, marker.Arrangement, out var refusal) is not { } arrangement) return refusal!;
        var request = marker.Change;
        if (request is { Op: ChartStructureOp.Remove, From: { } from } && string.IsNullOrWhiteSpace(request.OldName))
        {
            // A removal by position alone quotes the name of the marker standing there.
            if (ChartStructureProposalValidator.NameAt(arrangement, from, request.Kind) is not { } name)
            {
                var noun = request.Kind == ChartStructureKind.Section ? "section" : "phrase";
                return ChartOperationStepPlan.Refused(Codes.UnknownMarker, $"there is no {noun} here");
            }

            request = request with { OldName = name };
        }

        if (!ChartStructureProposalValidator.TryChange(request, arrangement, project.Beats, out var change, out var rejection))
            return ChartOperationStepPlan.Refused(rejection!.Code, rejection.Reason);

        var action = ChartStructureApplier.Build(arrangement, [change], out var applied, out _);
        if (action is null || applied == 0)
        {
            var noun = change.Kind == ChartStructureKind.Section ? "section" : "phrase";
            return ChartOperationStepPlan.Refused(Codes.Conflict, $"a {noun} is already there");
        }

        var withAnchors = ChartStructureGate.WithAnchors(arrangement, change, action, new FretAnchorGenerationService());
        if (!ReferenceEquals(withAnchors, change)) action = ChartStructureApplier.Build(arrangement, [withAnchors], out _, out _)!;
        return new ChartOperationStepPlan(PhraseStartHandShapeSplits.With(policy, project, arrangement, [withAnchors], action), 1, null);
    }
}

/// <summary>
///     The <see cref="SetArrangementTonesStep" /> on the allow-list: the arrangement tones proposal's own edit
///     (<see cref="ToneProposalPlanner.Slots" />), with the same refusals.
/// </summary>
internal sealed class SetArrangementTonesStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(SetArrangementTonesStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var tones = (SetArrangementTonesStep)step;
        if (EventStepPlan.Resolve(project, tones.Arrangement, out var refusal) is not { } arrangement) return refusal!;
        if (tones.Default is null && tones.Tones is null)
            return ChartOperationStepPlan.Refused(Codes.Malformed, "the step needs the tone list (tones), the starting tone (default) or both");

        var plan = ToneProposalPlanner.Slots(project, arrangement, new ArrangementTonesProposal(tones.Default, tones.Tones), out var rejection);
        return plan is null
            ? ChartOperationStepPlan.Refused(rejection!.Code, rejection.Reason)
            : new ChartOperationStepPlan(plan.Action, plan.Changes.Count, null);
    }
}
