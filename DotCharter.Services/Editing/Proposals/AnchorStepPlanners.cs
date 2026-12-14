using DotCharter.Services.State;
using Codes = DotCharter.Services.Editing.Proposals.ChartProposalRejectionCodes;

namespace DotCharter.Services.Editing.Proposals;

/// <summary>
///     The <see cref="SetAnchorStep" /> on the allow-list: the editor's anchor tool (<see cref="AddAnchorsAction" />, the
///     width of the anchor in force before it, else 4) for a new anchor, and its fret and width nudge
///     (<see cref="MutateAnchorsAction" />) for the one already there. Fret and width pass the anchor proposal's own check.
/// </summary>
internal sealed class SetAnchorStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(SetAnchorStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var set = (SetAnchorStep)step;
        if (AnchorStepPlan.Resolve(project, set.Arrangement, set.Level, set.At, out var refusal) is not var (arrangement, level))
            return refusal!;
        var there = AnchorStepPlan.At(level, set.At);
        var width = set.Width ?? there?.Width ?? FretAnchorLookup.InEffectAt([.. level.Anchors], set.At)?.Width ?? 4;
        if (AnchorStepPlan.CheckFrets(set.At, set.Fret, width, arrangement.Capo) is { } bad) return bad;
        if (there is null) return new ChartOperationStepPlan(new AddAnchorsAction(level.Anchors, [new FretAnchor(set.At, set.Fret, width)]), 1, null);

        var changed = there.Clone();
        changed.Fret = set.Fret;
        changed.Width = width;
        return AnchorStepPlan.Mutate(level, there, changed);
    }
}

/// <summary>The <see cref="MoveAnchorStep" /> on the allow-list: the editor's move in time (<see cref="MutateAnchorsAction" />).</summary>
internal sealed class MoveAnchorStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(MoveAnchorStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var move = (MoveAnchorStep)step;
        if (AnchorStepPlan.Resolve(project, move.Arrangement, move.Level, move.At, out var refusal) is not var (_, level)) return refusal!;
        if (AnchorStepPlan.CheckPosition(project, move.MoveTo) is { } offGrid) return offGrid;
        if (AnchorStepPlan.At(level, move.At) is not { } anchor) return AnchorStepPlan.Missing();
        if (move.MoveTo != move.At && AnchorStepPlan.At(level, move.MoveTo) is not null)
            return ChartOperationStepPlan.Refused(Codes.AnchorPlacement, "another anchor is already where it would move to");

        var moved = anchor.Clone();
        moved.Position = move.MoveTo;
        return AnchorStepPlan.Mutate(level, anchor, moved);
    }
}

/// <summary>The <see cref="RemoveAnchorStep" /> on the allow-list: the editor's Delete on one anchor (<see cref="RemoveAnchorsAction" />).</summary>
internal sealed class RemoveAnchorStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(RemoveAnchorStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var remove = (RemoveAnchorStep)step;
        if (AnchorStepPlan.Resolve(project, remove.Arrangement, remove.Level, remove.At, out var refusal) is not var (_, level)) return refusal!;
        return AnchorStepPlan.At(level, remove.At) is { } anchor
            ? new ChartOperationStepPlan(new RemoveAnchorsAction(level.Anchors, [anchor]), 1, null)
            : AnchorStepPlan.Missing();
    }
}

/// <summary>The <see cref="SetAnchorWidthStep" /> on the allow-list: the editor's width nudge (<see cref="MutateAnchorsAction" />) to one width.</summary>
internal sealed class SetAnchorWidthStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(SetAnchorWidthStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var set = (SetAnchorWidthStep)step;
        if (AnchorStepPlan.Resolve(project, set.Arrangement, set.Level, set.At, out var refusal) is not var (arrangement, level))
            return refusal!;
        if (AnchorStepPlan.At(level, set.At) is not { } anchor) return AnchorStepPlan.Missing();
        if (AnchorStepPlan.CheckFrets(set.At, anchor.Fret, set.Width, arrangement.Capo) is { } bad) return bad;

        var changed = anchor.Clone();
        changed.Width = set.Width;
        return AnchorStepPlan.Mutate(level, anchor, changed);
    }
}

/// <summary>What the anchor steps share: the level, the position check, the anchor there and the one-anchor edit.</summary>
internal static class AnchorStepPlan
{
    /// <summary>The arrangement and level (the hardest when none is named), with <paramref name="at" /> on the beat map; or the refusal.</summary>
    public static (Arrangement Arrangement, ChartLevel Level)? Resolve(ChartProject project, ChartArrangementTarget target, int? level,
        FractionalPosition at, out ChartOperationStepPlan? refusal)
    {
        if (ChordStepPlan.Resolve(project, target, level, out refusal) is not { } resolved) return null;
        refusal = CheckPosition(project, at);
        return refusal is null ? resolved : null;
    }

    /// <summary>A position inside the song's beat map, or the refusal.</summary>
    public static ChartOperationStepPlan? CheckPosition(ChartProject project, FractionalPosition at) =>
        at.BeatId >= 0 && at.BeatId < project.Beats.Count
            ? null
            : ChartOperationStepPlan.Refused(Codes.OffGrid, "an anchor sits inside the song's beat map");

    /// <summary>The anchor of <paramref name="level" /> at <paramref name="at" />, or null.</summary>
    public static FretAnchor? At(ChartLevel level, FractionalPosition at) => level.Anchors.FirstOrDefault(a => a.Position == at);

    /// <summary>No anchor where the step names one.</summary>
    public static ChartOperationStepPlan Missing() =>
        ChartOperationStepPlan.Refused(Codes.AnchorPlacement, "there is no anchor here on this level; see get_anchors");

    /// <summary>The anchor proposal's fret and width check (<see cref="ChartAnchorProposalValidator.CheckFrets" />), or null.</summary>
    public static ChartOperationStepPlan? CheckFrets(FractionalPosition at, int fret, int width, int capo) =>
        ChartAnchorProposalValidator.CheckFrets(new ProposalAnchor(at, fret, width), capo) is { } bad
            ? ChartOperationStepPlan.Refused(bad.Code, bad.Reason)
            : null;

    /// <summary><paramref name="anchor" /> changed to <paramref name="changed" />; refused when nothing changes.</summary>
    public static ChartOperationStepPlan Mutate(ChartLevel level, FretAnchor anchor, FretAnchor changed) =>
        ChartActionStateComparer.AnchorsEqual(anchor, changed)
            ? ChartOperationStepPlan.Refused(Codes.NoChange, "the anchor is already like that")
            : new ChartOperationStepPlan(new MutateAnchorsAction(level.Anchors, [anchor], [anchor.Clone()], [changed]), 1, null);
}
