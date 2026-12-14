using DotCharter.Core.Linking;
using DotCharter.Services.State;

namespace DotCharter.Services.Editing.Linking;

/// <summary>What "copy to near repeats" carries from the source bar.</summary>
public enum NearRepeatCopyMode
{
    /// <summary>The whole bar, as a link copies it (<see cref="LinkedRunCopier.Plan" />).</summary>
    Bar,

    /// <summary>Only the notes where the source differs from each near repeat; the rest of each bar stays.</summary>
    EditedNotes
}

/// <summary>
///     What <see cref="NearRepeatCopy.Plan" /> found: the undo step (null when nothing nearly repeats the bar), the
///     bars it changes (indexes into the measure grid, in order) and, when linking was asked for, why the bars could
///     not be linked (<see cref="LinkCreateRefusal.None" /> when they were, or when linking was not asked for).
/// </summary>
public sealed record NearRepeatCopyPlan(IChartAction? Action, IReadOnlyList<int> Measures, LinkCreateRefusal LinkRefusal)
{
    /// <summary>The bar numbers of <see cref="Measures" />, as the timeline prints them (<see cref="BarCount" />).</summary>
    public IReadOnlyList<int> Bars { get; init; } = [];
}

/// <summary>
///     "Copy to near repeats": the bar the selection starts in is copied onto every bar of the same
///     arrangement that nearly repeats it (<see cref="NearRepeatFinder.NearRepeatsOf" />), on the hardest level, as
///     one undo step. Bars that already play it exactly, and bars that are not near repeats, are left alone. With
///     <c>link</c> the source and its copies are then linked (a new group, or the source's own group).
/// </summary>
public static class NearRepeatCopy
{
    public static NearRepeatCopyPlan Plan(ChartProject project, Arrangement arrangement, FractionalPosition at,
        NearRepeatCopyMode mode, bool link, MeasureContentOptions rule)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(arrangement);
        ArgumentNullException.ThrowIfNull(rule);
        var none = new NearRepeatCopyPlan(null, [], LinkCreateRefusal.None);
        if (arrangement.Levels.MaxBy(l => l.DifficultyIndex) is not { } level) return none;
        var matcher = new MeasureContentIndex(arrangement, level, project.Beats, MeasureContentOptions.SoundsOnly);
        var measures = matcher.Measures;
        var sourceMeasure = -1;
        for (var m = 0; m < measures.Count && sourceMeasure < 0; m++)
        {
            if (measures[m].Start <= at && at < measures[m].End) sourceMeasure = m;
        }

        if (sourceMeasure < 0) return none;
        var targets = NearRepeatFinder.NearRepeatsOf(matcher, sourceMeasure);
        if (targets.Count == 0) return none;

        var source = measures[sourceMeasure];
        var sourceIndex = new MeasureContentIndex(arrangement, level, project.Beats, rule);
        var cleanUp = LinkReconciler.CleanUp(project, rule);
        var steps = targets.Select(m =>
        {
            var copy = mode == NearRepeatCopyMode.Bar
                ? LinkedRunCopier.Plan(sourceIndex, source.Start, source.End, arrangement, level, measures[m].Start, project.Beats, rule)
                : EditedNotes(matcher, sourceMeasure, m, arrangement, level, measures[m].StartBeat - source.StartBeat);
            return new LinkCopyStep(copy, cleanUp, "");
        }).ToList();
        IChartAction action = new NearRepeatCopyAction(steps);
        var bars = targets.Select(m => BarAt(project.Beats, measures[m].StartBeat)).ToList();
        if (!link) return new NearRepeatCopyPlan(action, targets, LinkCreateRefusal.None) { Bars = bars };

        action.Execute();
        try
        {
            var refusal = Link(project, arrangement, source, [.. targets.Select(m => measures[m])], rule, out var linked);
            return new NearRepeatCopyPlan(linked is null ? action : new CompositeAction([action, linked]), targets, refusal) { Bars = bars };
        }
        finally
        {
            action.Undo();
        }
    }

    private static int BarAt(IList<BeatMarker> beats, int beat)
    {
        var count = BarCount.Zero;
        for (var i = 0; i <= beat && i < beats.Count; i++) count = count.Advance(beats[i].IsMeasure);
        return count.Bar;
    }

    private static LinkedRunCopy EditedNotes(MeasureContentIndex matcher, int source, int target, Arrangement arrangement,
        ChartLevel level, int delta)
    {
        var differences = NearRepeatFinder.Differences(matcher, source, target);
        return LinkedRunCopier.PlanSounds(arrangement, level, differences.Select(d => d.Other).OfType<ITimedElement>(),
            differences.Select(d => d.Reference).OfType<ITimedElement>(), delta);
    }

    /// <summary>Links the copies to the source: into the source's group when it has one, else as a new group.</summary>
    private static LinkCreateRefusal Link(ChartProject project, Arrangement arrangement, MeasureSpan source,
        IReadOnlyList<MeasureSpan> targets, MeasureContentOptions rule, out IChartAction? action)
    {
        action = null;
        var runs = targets.Select(t => new LinkRunRequest(arrangement, t.Start, t.End)).ToList();
        var group = project.LinkGroups.FirstOrDefault(g => g.Placements.Any(p =>
            ReferenceEquals(p.Arrangement, arrangement) && p.Position == source.Start && p.EndPosition == source.End));
        if (group is null)
        {
            var refusal = LinkGroupCreator.TryBuild(project, [new LinkRunRequest(arrangement, source.Start, source.End), .. runs],
                SectionMarkers.At(arrangement, source.Start), rule, out var created);
            action = refusal == LinkCreateRefusal.None ? created : null;
            return refusal;
        }

        var done = new List<IChartAction>();
        try
        {
            foreach (var run in runs)
            {
                if (LinkGroupEdits.AddPlacement(project, group.Id, run) is not { } add) return LinkCreateRefusal.DifferentContent;
                add.Execute();
                done.Add(add);
            }
        }
        finally
        {
            for (var i = done.Count - 1; i >= 0; i--) done[i].Undo();
        }

        action = new CompositeAction(done);
        return LinkCreateRefusal.None;
    }
}

/// <summary>The copies of one "copy to near repeats", each with the clean-up pass over its level, as one undo step.</summary>
internal sealed class NearRepeatCopyAction(IReadOnlyList<LinkCopyStep> steps) : IChartAction, ILinkPolicyAction
{
    /// <summary>An editing gesture: a copy that lands in a linked bar is carried to that bar's group.</summary>
    public LinkPolicy LinkPolicy => LinkPolicy.Propagate;

    public void Execute()
    {
        foreach (var step in steps) step.Apply();
    }

    public void Undo()
    {
        for (var i = steps.Count - 1; i >= 0; i--) steps[i].Revert();
    }
}
