using DotCharter.Services.Editing.Fingering;
using DotCharter.Services.Editing.ChordShapes;
using DotCharter.Services.Editing.HandShapes;
using DotCharter.Services.Editing.Highway;
using DotCharter.Services.State;
using Codes = DotCharter.Services.Editing.Proposals.ChartProposalRejectionCodes;

namespace DotCharter.Services.Editing.Proposals;

/// <summary>What the hand-shape steps share: the level and the bar that starts at a beat.</summary>
internal static class HandShapeStepPlan
{
    /// <summary>The bar of <paramref name="level" /> that starts at <paramref name="at" />, or the refusal.</summary>
    public static HandShape? Find(ChartLevel level, FractionalPosition at, out ChartOperationStepPlan? refusal)
    {
        var shape = level.HandShapes.FirstOrDefault(h => h.Position == at);
        refusal = shape is null
            ? ChartOperationStepPlan.Refused(Codes.UnknownHandShape, "there is no hand shape starting at that beat; read them with get_hand_shapes")
            : null;
        return shape;
    }

    /// <summary>True for a whole or fractional beat inside the song's beat map.</summary>
    public static bool OnMap(ChartProject project, FractionalPosition position) =>
        position.BeatId >= 0 && position.BeatId < project.Beats.Count;
}

/// <summary>
///     The <see cref="SetHandShapeSpanStep" /> on the allow-list: the bar resize (<see cref="HandShapeResize" />, the plan the
///     timeline wheel builds), so the grip follows the span and the whole edit is one node.
/// </summary>
internal sealed class SetHandShapeSpanStepPlanner(IChordNamingPolicy policy) : IChartOperationStepPlanner
{
    public Type StepType => typeof(SetHandShapeSpanStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var set = (SetHandShapeSpanStep)step;
        if (ChordStepPlan.Resolve(project, set.Arrangement, set.Level, out var refusal) is not var (arrangement, level)) return refusal!;
        if (HandShapeStepPlan.Find(level, set.At, out refusal) is not { } shape) return refusal!;
        if (set.Start is null && set.End is null) return ChartOperationStepPlan.Refused(Codes.NoChange, "the step names neither a start nor an end");

        var start = set.Start ?? shape.Position;
        var end = set.End ?? shape.EndPosition;
        if (!HandShapeStepPlan.OnMap(project, start) || !HandShapeStepPlan.OnMap(project, end))
            return ChartOperationStepPlan.Refused(Codes.OffGrid, "a hand shape lies inside the song's beat map");
        if (end <= start) return ChartOperationStepPlan.Refused(Codes.Malformed, "a hand shape ends after it starts");
        if (start == shape.Position && end == shape.EndPosition)
            return ChartOperationStepPlan.Refused(Codes.NoChange, "the hand shape already has this start and end");
        if (level.HandShapes.FirstOrDefault(h => !ReferenceEquals(h, shape) && h.Position < end && h.EndPosition > start) is { } other)
        {
            return ChartOperationStepPlan.Refused(Codes.Conflict,
                $"the new span would overlap the hand shape starting at {other.Position}; move or remove it first");
        }

        var old = shape.Clone();
        var next = shape.Clone();
        next.Position = start;
        next.EndPosition = end;
        var grips = new List<ResizeHandShapesAction.GripRewrite>();
        var minted = new List<ChordTemplate>();
        HandShapeResize.RebuildGrips(policy, new FingeringGenerationService(), arrangement, set.Config.SyncHandShapeToChordTemplate,
            level.Notes, level.Chords, level.HandShapes, [shape], [next], grips, minted);
        return new ChartOperationStepPlan(HandShapeResize.Build(level.HandShapes, arrangement, [shape], [old], [next], grips, minted, null), 1, null);
    }
}

/// <summary>
///     The <see cref="SplitHandShapeStep" /> on the allow-list: the editor's split (<see cref="HandShapeSplitter.ComputeSplits" />
///     and <see cref="HandShapeSplitter.PlanSplits" />, the same plan), committed through the highway's drag-and-drop command.
/// </summary>
internal sealed class SplitHandShapeStepPlanner(IChordNamingPolicy policy) : IChartOperationStepPlanner
{
    public Type StepType => typeof(SplitHandShapeStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var split = (SplitHandShapeStep)step;
        if (ChordStepPlan.Resolve(project, split.Arrangement, split.Level, out var refusal) is not var (arrangement, level)) return refusal!;
        if (HandShapeStepPlan.Find(level, split.At, out refusal) is not { } shape) return refusal!;

        var splits = HandShapeSplitter.ComputeSplits([shape], [split.SplitAt]);
        if (splits.Count == 0)
            return ChartOperationStepPlan.Refused(Codes.Malformed, "the split beat must lie strictly inside the hand shape, not on its start or end");

        var plan = HandShapeSplitter.PlanSplits(new FingeringGenerationService(), split.Config.SyncHandShapeToChordTemplate, arrangement,
            level.Notes, level.Chords, splits);
        var additional = new List<IChartAction>();
        if (plan.NewTemplates.Count > 0) additional.Add(new AddChordTemplatesAction(arrangement.ChordTemplates, plan.NewTemplates));
        return HandShapeBarCommit.Build(policy, project, arrangement, level, plan.Replaced, plan.Added, additional, split.Config) is { } action
            ? new ChartOperationStepPlan(action, plan.Added.Count, null)
            : ChartOperationStepPlan.Refused(Codes.NoChange, "the split changes nothing");
    }
}

/// <summary>
///     The <see cref="MergeHandShapesStep" /> on the allow-list: the bar grows to the next bar's end through the resize
///     (<see cref="HandShapeResize" />) and the next bar is removed, in one action.
/// </summary>
internal sealed class MergeHandShapesStepPlanner(IChordNamingPolicy policy) : IChartOperationStepPlanner
{
    public Type StepType => typeof(MergeHandShapesStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var merge = (MergeHandShapesStep)step;
        if (ChordStepPlan.Resolve(project, merge.Arrangement, merge.Level, out var refusal) is not var (arrangement, level)) return refusal!;
        if (HandShapeStepPlan.Find(level, merge.At, out refusal) is not { } shape) return refusal!;
        var following = level.HandShapes.Where(h => h.Position > shape.Position).OrderBy(h => h.Position).FirstOrDefault();
        if (following is null)
            return ChartOperationStepPlan.Refused(Codes.UnknownHandShape, "there is no hand shape after that one to merge with");

        var old = shape.Clone();
        var next = shape.Clone();
        next.EndPosition = FractionalPosition.Max(shape.EndPosition, following.EndPosition);
        var grips = new List<ResizeHandShapesAction.GripRewrite>();
        var minted = new List<ChordTemplate>();
        HandShapeResize.RebuildGrips(policy, new FingeringGenerationService(), arrangement, merge.Config.SyncHandShapeToChordTemplate,
            level.Notes, level.Chords, level.HandShapes.Where(h => !ReferenceEquals(h, following)), [shape], [next], grips, minted);
        var action = new CompositeAction([
            new ResizeHandShapesAction(level.HandShapes, [shape], [old], [next], arrangement.ChordTemplates, grips, minted, null),
            new RemoveHandShapesAction(level.HandShapes, [following])
        ]);
        return new ChartOperationStepPlan(StrandedShapes.Wrap(arrangement, action), 2, null);
    }
}

/// <summary>The <see cref="RemoveHandShapeStep" /> on the allow-list: the bar removed, with a grip it leaves unused.</summary>
internal sealed class RemoveHandShapeStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(RemoveHandShapeStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var remove = (RemoveHandShapeStep)step;
        if (ChordStepPlan.Resolve(project, remove.Arrangement, remove.Level, out var refusal) is not var (arrangement, level)) return refusal!;
        if (HandShapeStepPlan.Find(level, remove.At, out refusal) is not { } shape) return refusal!;
        return new ChartOperationStepPlan(StrandedShapes.Wrap(arrangement, new RemoveHandShapesAction(level.HandShapes, [shape])), 1, null);
    }
}

/// <summary>
///     The <see cref="GenerateGripStep" /> on the allow-list: Generate hand shape from selection with every sound of the span
///     selected (<see cref="HandShapeFromSelectionGenerator.Plan" />, the editor's own plan, not an arpeggio), committed through
///     the highway's drag-and-drop command on the span's level (<see cref="HandShapeBarCommit" />).
/// </summary>
internal sealed class GenerateGripStepPlanner(IChordNamingPolicy policy) : IChartOperationStepPlanner
{
    public Type StepType => typeof(GenerateGripStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var grip = (GenerateGripStep)step;
        if (ChordStepPlan.Resolve(project, grip.Span, out var refusal) is not var (arrangement, level)) return refusal!;

        var notes = ChordStepPlan.Notes(level, grip.Span).ToHashSet();
        var chords = level.Chords.Where(c => ChordStepPlan.In(grip.Span, c.Position)).ToHashSet();
        if (notes.Count == 0 && chords.Count == 0) return ChordStepPlan.Nothing(grip.Span, "no note or chord");

        var plan = HandShapeFromSelectionGenerator.Plan(policy, project, arrangement, level.Notes, level.Chords, notes, chords, arpeggio: false,
            new FingeringGenerationService(), level.Anchors);
        if (plan is null) return ChordStepPlan.Nothing(grip.Span, "no run of notes to put a hand shape over");
        return HandShapeBarCommit.Build(policy, project, arrangement, level, plan, grip.Config) is { } action
            ? new ChartOperationStepPlan(action, plan.NewHandShapes.Count, null)
            : ChordStepPlan.Nothing(grip.Span, "no hand shape the drop would add");
    }
}
