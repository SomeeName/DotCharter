using DotCharter.Core.Linking;
using DotCharter.Services.Editing.Linking;
using DotCharter.Services.State;

namespace DotCharter.Services.Editing.Proposals;

/// <summary>
///     The link steps on the allow-list. Each wraps the editor's own link edit (<see cref="LinkGroupCreator" />,
///     <see cref="LinkSuggestionFinder.LinkAll" />, <see cref="LinkGroupEdits" />), so the link rules
///     (<see cref="LinkCompatibility" />, whole measures, no overlap, equal content) are the editor's, never restated.
///     Their actions only change the link groups and the run edges, and declare <see cref="LinkPolicy.Retain" />.
/// </summary>
internal static class LinkStepPlanning
{
    public static ChartOperationStepPlan Unknown(ChartArrangementTarget target) =>
        ChartOperationStepPlan.Refused(ChartProposalRejectionCodes.UnknownArrangement,
            $"there is no arrangement {target.Index} named \"{target.Name}\"");

    public static ChartOperationStepPlan UnknownGroup(LinkGroupTarget group) =>
        ChartOperationStepPlan.Refused(ChartProposalRejectionCodes.UnknownLinkGroup,
            $"there is no link group {group.Letter} with id {group.Id}; read get_link_groups again");

    public static ChartOperationStepPlan Failed(string reason) =>
        ChartOperationStepPlan.Refused(ChartProposalRejectionCodes.StepFailed, reason);

    /// <summary>The runs as the link edits take them, or the first one that names no arrangement.</summary>
    public static List<LinkRunRequest>? Runs(ChartProject project, IReadOnlyList<LinkRunTarget>? runs, out ChartOperationStepPlan? refused)
    {
        refused = null;
        if (runs is null || runs.Count == 0)
        {
            refused = Failed("the step names no runs");
            return null;
        }

        var requests = new List<LinkRunRequest>(runs.Count);
        foreach (var run in runs)
        {
            if (run.Arrangement.Resolve(project) is not { } arrangement)
            {
                refused = Unknown(run.Arrangement);
                return null;
            }

            if (run.End <= run.Start)
            {
                refused = Failed("a run ends before it starts");
                return null;
            }

            requests.Add(new LinkRunRequest(arrangement, run.Start, run.End));
        }

        return requests;
    }

    /// <summary>Plans one edit per item on the state the edits before it leave, then puts the project back.</summary>
    public static ChartOperationStepPlan Sequence<T>(IReadOnlyList<T> items, Func<T, IChartAction?> plan, Func<T, string> refusal)
    {
        var done = new List<IChartAction>(items.Count);
        try
        {
            foreach (var item in items)
            {
                if (plan(item) is not { } action) return Failed(refusal(item));
                action.Execute();
                done.Add(action);
            }

            return new ChartOperationStepPlan(new CompositeAction(done), done.Count, null);
        }
        finally
        {
            for (var i = done.Count - 1; i >= 0; i--) done[i].Undo();
        }
    }

    public static string Why(LinkCreateRefusal refusal) => refusal switch
    {
        LinkCreateRefusal.TooFewRuns => "a link needs at least two runs",
        LinkCreateRefusal.ArrangementNotInProject => "a run's arrangement is not in the project",
        LinkCreateRefusal.IncompatibleArrangements =>
            "the arrangements cannot share links (strings, tuning and capo must match, never bass with guitar, never play-only)",
        LinkCreateRefusal.NotWholeMeasures => "a run is not whole measures",
        LinkCreateRefusal.DifferentMeasures => "the runs do not cover the same measure shapes (time signatures and lengths)",
        LinkCreateRefusal.Overlap => "a run overlaps another run or part of an existing link",
        LinkCreateRefusal.Empty => "a run plays nothing",
        LinkCreateRefusal.DifferentContent => "the runs do not play the same",
        _ => refusal.ToString()
    };
}

/// <summary>The <see cref="CreateLinkStep" />: <see cref="LinkGroupCreator.TryBuild" />, as the editor's Link command.</summary>
internal sealed class CreateLinkStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(CreateLinkStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var create = (CreateLinkStep)step;
        if (LinkStepPlanning.Runs(project, create.Runs, out var refused) is not { } runs) return refused!;
        var name = string.IsNullOrWhiteSpace(create.GroupName)
            ? SectionMarkers.At(runs[0].Arrangement, runs[0].Start)
            : create.GroupName.Trim();
        var refusal = LinkGroupCreator.TryBuild(project, runs, name, create.Rule, out var action);
        return refusal == LinkCreateRefusal.None
            ? new ChartOperationStepPlan(action, runs.Count, null)
            : LinkStepPlanning.Failed(LinkStepPlanning.Why(refusal));
    }
}

/// <summary>
///     The <see cref="LinkAllStep" />: the editor's suggestion finder over the named arrangements, then Link all. Near
///     matches and runs that do not qualify any more are skipped, as in the editor; nothing linkable refuses the step.
/// </summary>
internal sealed class LinkAllStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(LinkAllStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var all = (LinkAllStep)step;
        if (all.Arrangements is null || all.Arrangements.Count == 0) return LinkStepPlanning.Failed("the step names no arrangements");
        var arrangements = new List<Arrangement>();
        foreach (var target in all.Arrangements)
        {
            if (target.Resolve(project) is not { } arrangement) return LinkStepPlanning.Unknown(target);
            arrangements.Add(arrangement);
        }

        var suggestions = LinkSuggestionFinder.Find(project, arrangements, null, all.Rule);
        var result = LinkSuggestionFinder.LinkAll(project, suggestions, all.Rule);
        if (result.Action is not CompositeAction linked)
        {
            return LinkStepPlanning.Failed(suggestions.Count == 0
                ? "nothing in these arrangements repeats where it could be linked"
                : $"none of the {suggestions.Count} suggestions can be linked as they are (near matches or refused)");
        }

        return new ChartOperationStepPlan(linked, linked.Actions.Count, null);
    }
}

/// <summary>The <see cref="AddLinkPlacementStep" />: <see cref="LinkGroupEdits.AddPlacement(ChartProject, string, LinkRunRequest)" /> per run, in order.</summary>
internal sealed class AddLinkPlacementStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(AddLinkPlacementStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var add = (AddLinkPlacementStep)step;
        if (add.Group.Resolve(project) is not { } group) return LinkStepPlanning.UnknownGroup(add.Group);
        if (LinkStepPlanning.Runs(project, add.Runs, out var refused) is not { } runs) return refused!;
        return LinkStepPlanning.Sequence(runs, run => LinkGroupEdits.AddPlacement(project, group.Id, run),
            run => $"the run in \"{run.Arrangement.Name}\" does not qualify for link group {group.Letter} " +
                "(compatible arrangement, the group's measures, no overlap, the same content under the group's rule)");
    }
}

/// <summary>The <see cref="UnlinkStep" />: <see cref="LinkGroupEdits.Unlink" />; every run must be one of the group's placements.</summary>
internal sealed class UnlinkStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(UnlinkStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var unlink = (UnlinkStep)step;
        if (unlink.Group.Resolve(project) is not { } group) return LinkStepPlanning.UnknownGroup(unlink.Group);
        if (LinkStepPlanning.Runs(project, unlink.Runs, out var refused) is not { } runs) return refused!;
        var placements = new List<LinkPlacement>(runs.Count);
        foreach (var run in runs)
        {
            if (group.Placements.FirstOrDefault(p => ReferenceEquals(p.Arrangement, run.Arrangement) && p.Position == run.Start &&
                    p.EndPosition == run.End) is not { } placement)
            {
                return LinkStepPlanning.Failed($"link group {group.Letter} has no placement in \"{run.Arrangement.Name}\" on those measures");
            }

            placements.Add(placement);
        }

        return LinkGroupEdits.Unlink(project, group.Id, placements) is { } action
            ? new ChartOperationStepPlan(action, placements.Count, null)
            : LinkStepPlanning.Failed("the step unlinks nothing");
    }
}

/// <summary>
///     The <see cref="UnlinkAllStep" />: every group with no placement outside the named arrangements is deleted
///     (<see cref="LinkGroupEdits.Delete" />); a group that also has placements elsewhere only loses the named ones
///     (<see cref="LinkGroupEdits.Unlink" />). No arrangements named means every group goes.
/// </summary>
internal sealed class UnlinkAllStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(UnlinkAllStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var all = (UnlinkAllStep)step;
        HashSet<Arrangement>? named = null;
        if (all.Arrangements is { Count: > 0 } targets)
        {
            named = new HashSet<Arrangement>(ReferenceEqualityComparer.Instance);
            foreach (var target in targets)
            {
                if (target.Resolve(project) is not { } arrangement) return LinkStepPlanning.Unknown(target);
                named.Add(arrangement);
            }
        }

        bool Named(LinkPlacement p) => named is null || (p.Arrangement is { } a && named.Contains(a));
        var groups = project.LinkGroups.Where(g => g.Placements.Any(Named)).Select(g => g.Id).ToList();
        if (groups.Count == 0)
            return LinkStepPlanning.Failed(named is null ? "the project has no link groups" : "the named arrangements have no links");
        return LinkStepPlanning.Sequence(groups, id => Remove(project, id, Named), id => $"link group {id} cannot be unlinked");
    }

    // The whole group when every placement is in the named arrangements, else only the named placements.
    private static IChartAction? Remove(ChartProject project, string id, Func<LinkPlacement, bool> named)
    {
        var group = project.LinkGroups.First(g => g.Id == id);
        return group.Placements.All(named)
            ? LinkGroupEdits.Delete(project, id)
            : LinkGroupEdits.Unlink(project, id, [.. group.Placements.Where(named)]);
    }
}

/// <summary>The <see cref="SplitLinkGroupStep" />: <see cref="LinkGroupEdits.SplitByArrangement" />.</summary>
internal sealed class SplitLinkGroupStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(SplitLinkGroupStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var split = (SplitLinkGroupStep)step;
        if (split.Group.Resolve(project) is not { } group) return LinkStepPlanning.UnknownGroup(split.Group);
        return LinkGroupEdits.SplitByArrangement(project, group.Id) is { } action
            ? new ChartOperationStepPlan(action, 1, null)
            : LinkStepPlanning.Failed($"link group {group.Letter} is in one arrangement only");
    }
}

/// <summary>The <see cref="RenameLinkGroupStep" />: <see cref="LinkGroupEdits.Rename" />.</summary>
internal sealed class RenameLinkGroupStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(RenameLinkGroupStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var rename = (RenameLinkGroupStep)step;
        if (rename.Group.Resolve(project) is not { } group) return LinkStepPlanning.UnknownGroup(rename.Group);
        return LinkGroupEdits.Rename(project, group.Id, rename.NewName ?? "") is { } action
            ? new ChartOperationStepPlan(action, 1, null)
            : LinkStepPlanning.Failed("the new name is blank or the group's name already");
    }
}

/// <summary>
///     The <see cref="CopyToNearRepeatsStep" />: <see cref="NearRepeatCopy.Plan" />, as the editor's command. Each bar it
///     changes is one line of the plan's notes; a bar nothing nearly repeats refuses the step, and so does a link
///     that was asked for and cannot be made.
/// </summary>
internal sealed class CopyToNearRepeatsStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(CopyToNearRepeatsStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var copy = (CopyToNearRepeatsStep)step;
        if (copy.Arrangement.Resolve(project) is not { } arrangement) return LinkStepPlanning.Unknown(copy.Arrangement);
        var plan = NearRepeatCopy.Plan(project, arrangement, copy.Bar,
            copy.EditedNotesOnly ? NearRepeatCopyMode.EditedNotes : NearRepeatCopyMode.Bar, copy.Link, copy.Rule);
        if (plan.Action is null) return LinkStepPlanning.Failed("no other bar plays this one except for one or two notes");
        if (plan.LinkRefusal != LinkCreateRefusal.None)
            return LinkStepPlanning.Failed("the bars were copied but cannot be linked: " + LinkStepPlanning.Why(plan.LinkRefusal));
        return new ChartOperationStepPlan(plan.Action, plan.Measures.Count, null)
        {
            Notes = [.. plan.Bars.Select(bar => $"copied onto bar {bar}")]
        };
    }
}
