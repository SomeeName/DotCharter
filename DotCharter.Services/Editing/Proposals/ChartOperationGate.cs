using DotCharter.Services.Editing.Quality;

namespace DotCharter.Services.Editing.Proposals;

/// <summary>
///     The rule half of checking a chart-steps proposal, the way <see cref="ChartStructureGate" /> checks structure: the
///     steps are planned and run on a scratch copy of the project as one composite, and the quality report's findings
///     run before and after. A step that cannot run, or a result that adds a finding, rejects the whole proposal. The
///     findings before are moved through the steps' own time map (<see cref="ChartOperationPlan.MapMs" />), so a finding
///     that only moved with its note, under a tempo change, is not a new one.
/// </summary>
public static class ChartOperationGate
{
    /// <summary>
    ///     Checks <paramref name="steps" /> on a copy of <paramref name="project" />: the plan, or null with every reason
    ///     why not in <paramref name="rejections" />. Every step that cannot run is listed, and the chart findings the
    ///     steps that did run would add are listed too, each at its own place, so one answer names every problem.
    /// </summary>
    public static ChartOperationPlan? Check(ChartProject project, IReadOnlyList<ChartOperationStep> steps,
        ChartOperationRegistry registry, ChartQualityReporter reporter, out IReadOnlyList<ChartProposalRejection> rejections,
        Func<QualityFinding, string>? findingText = null)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(reporter);
        // A step that writes outside the chart (the riff library) writes nothing during the check.
        using var trial = PlanTrial.Enter();
        var scratch = ChartProjectCloner.Clone(project);
        var before = ChartProposalFindings.Read(reporter, scratch);
        // The findings' places before the steps run, read off the chart as it is now.
        var beatsBefore = scratch.Beats.ToList();
        var existed = new HashSet<Arrangement>(scratch.Arrangements, ReferenceEqualityComparer.Instance);
        var found = new List<ChartProposalRejection>();
        rejections = found;
        var plan = registry.PlanAll(scratch, steps, found);
        if (plan is null) return null;
        plan.Action.Execute();
        try
        {
            // A step that moves the chart in time (a tempo change, an inserted measure, silence at the start) moves the
            // findings the chart already had with their notes; those are compared where they landed, not as new ones.
            var moved = ChartProposalFindings.Count(before, plan.MapMs);
            var now = ChartProposalFindings.Count(reporter, scratch);
            found.AddRange(ChartProposalFindings.Rejections(moved, now, scratch.Beats, existed));
            if (found.Count > 0) return null;
            // The same two counts also say which findings are gone: no second check.
            var cleared = ChartProposalFindings.Cleared(before, now, plan.MapMs, beatsBefore, findingText ?? (f => f.Code));
            return plan with { Cleared = cleared };
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            found.Add(new(ChartProposalRejectionCodes.Rules, "the chart checks could not run on these steps: " + ex.Message));
            return null;
        }
        finally
        {
            // The scratch copy is dropped, but a step that writes outside the chart (the default start silence setting)
            // must not stay written by a check.
            plan.Action.Undo();
        }
    }
}
