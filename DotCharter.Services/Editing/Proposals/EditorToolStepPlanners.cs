using DotCharter.Services.Editing.ChordShapes;
using DotCharter.Services.Editing.Fingering;
using DotCharter.Services.Editing.HandShapes;
using DotCharter.Services.Editing.Maintenance;
using DotCharter.Services.Editing.Refret;
using DotCharter.Services.Editing.Tempo;
using Codes = DotCharter.Services.Editing.Proposals.ChartProposalRejectionCodes;

namespace DotCharter.Services.Editing.Proposals;

/// <summary>
///     The <see cref="RefretStep" /> on the allow-list: Tools ▸ Refret (<see cref="RefretRun" />, the same run) over the
///     first to the last sound of the span, written back as a snapshot of the project.
/// </summary>
internal sealed class RefretStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(RefretStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var span = ((RefretStep)step).Span;
        if (ChordStepPlan.Resolve(project, span, out var refusal) is not var (arrangement, level)) return refusal!;
        var onsets = level.Notes.Select(n => n.Position).Concat(level.Chords.Select(c => c.Position)).Where(p => ChordStepPlan.In(span, p)).ToList();
        if (onsets.Count == 0) return ChordStepPlan.Nothing(span, "no note or chord");

        var engine = new RefretService(new FretAnchorGenerationService(), new FingeringGenerationService());
        var run = RefretRun.Execute(engine, project, arrangement, arrangement.Levels.IndexOf(level), (onsets.Min(), onsets.Max()));
        if (!run.Result.HasChanges) return ChordStepPlan.Nothing(span, "nothing the refret would move");

        var after = ChartProjectCloner.Clone(project, retainIdentities: true);
        after.Arrangements[project.Arrangements.IndexOf(arrangement)] = run.Target;
        return TempoMapStepPlan.Snapshot(project, after, run.Result.SoundsChanged);
    }
}

/// <summary>
///     The <see cref="SlideInToSlideStep" /> on the allow-list: the Issues tab's I49 fix (<see cref="SlideInConversion.Plan" />,
///     the same plan) over every marked note of the span.
/// </summary>
internal sealed class SlideInToSlideStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(SlideInToSlideStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var span = ((SlideInToSlideStep)step).Span;
        if (ChordStepPlan.Resolve(project, span, out var refusal) is not var (arrangement, level)) return refusal!;
        var marked = ChordStepPlan.Notes(level, span).Where(n => n.SlideIn != SlideInDirection.None).ToList();
        if (marked.Count == 0) return ChordStepPlan.Nothing(span, "no note with a slide-in mark");

        var (action, converted, skipped) = SlideInConversion.Plan(arrangement, level, marked);
        return action is null
            ? ChordStepPlan.Nothing(span, $"no slide-in with room for a start note ({skipped} left as they are)")
            : new ChartOperationStepPlan(action, converted, null);
    }
}

/// <summary>
///     The <see cref="DoubleTimeStep" /> and <see cref="HalfTimeStep" /> on the allow-list: the editor's Double time and
///     Half time (<see cref="BeatScaleService.BuildScaleAction" />, the same action) over the span widened to whole measures
///     (<see cref="TempoScaleCoordinator.SnapToMeasureBounds" />), as the editor widens a selection.
/// </summary>
internal sealed class TempoScaleStepPlanner(Type stepType, double factor) : IChartOperationStepPlanner
{
    public Type StepType => stepType;

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var (start, end) = step switch
        {
            DoubleTimeStep d => (d.Start, d.End),
            HalfTimeStep h => (h.Start, h.End),
            _ => throw new ArgumentException($"not a tempo scale step: {step.Op}", nameof(step))
        };
        if (end <= start) return ChartOperationStepPlan.Refused(Codes.Malformed, "the range ends before it starts");
        if (project.IsBeatMapLocked) return ChartOperationStepPlan.Refused(Codes.BeatMapLocked, "the beat map is locked");

        var (startMs, endMs) = TempoScaleCoordinator.SnapToMeasureBounds(project.Beats,
            start.GetPositionMs(project.Beats), end.GetPositionMs(project.Beats));
        return new BeatScaleService().BuildScaleAction(project, startMs, endMs, factor) is { } action
            ? new ChartOperationStepPlan(action, 1, null)
            : ChartOperationStepPlan.Refused(Codes.NoChange, "the beats there do not change");
    }
}

/// <summary>
///     The <see cref="HandShapesFromLetRingStep" /> on the allow-list: Tools ▸ Hand shapes from let ring
///     (<see cref="LetRingHandShapes.Plan" />, the same plan) with every note and chord of the span as the selection.
/// </summary>
internal sealed class HandShapesFromLetRingStepPlanner(IChordNamingPolicy policy) : IChartOperationStepPlanner
{
    public Type StepType => typeof(HandShapesFromLetRingStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var letRing = (HandShapesFromLetRingStep)step;
        var span = letRing.Span;
        if (ChordStepPlan.Resolve(project, span, out var refusal) is not var (arrangement, level)) return refusal!;
        var selection = ChordStepPlan.Notes(level, span).Cast<ITimedElement>()
            .Concat(level.Chords.Where(c => ChordStepPlan.In(span, c.Position))).ToHashSet();
        if (selection.Count == 0) return ChordStepPlan.Nothing(span, "no note or chord");

        var (action, created, _) = LetRingHandShapes.Plan(policy, project, arrangement, level, project.Beats, selection, letRing.Config ?? new AppConfig());
        return action is null
            ? ChordStepPlan.Nothing(span, "no let-ring note a new hand shape would hold")
            : new ChartOperationStepPlan(action, created, null);
    }
}
