using DotCharter.Services.Editing.Proposals;
using DotCharter.Tone.Diagnostics;

namespace DotCharter.Mcp.Tools;

/// <summary>
///     get_proposal_conflicts and recheck_proposal: which steps of a held or stale propose_steps proposal do not fit the
///     chart and what changed at their spot (<see cref="ChartProposalConflicts" />), and a new proposal of the steps that
///     still fit, so a stale proposal is not rebuilt from a fresh read of the chart.
/// </summary>
internal sealed class McpProposalConflictTools(ChartProposalHost host, IUiDispatcher ui, IMcpOpenChart chart, McpProposalTools propose)
{
    public Task<object> ConflictsAsync(string source, WithdrawArgs a) => ui.InvokeAsync<object>(() =>
    {
        var project = McpChartScope.RequireProject(chart);
        var proposal = OwnSteps(source, a.Id);
        var grid = new McpGrid(project.Beats);
        var checks = ChartProposalConflicts.Of(proposal.Operations!, project);
        return new
        {
            id = proposal.Id,
            status = proposal.Status.ToString().ToLowerInvariant(),
            staleReason = proposal.StaleReason,
            outOfDate = host.OutOfDateReason(proposal.Id, project),
            steps = checks.Count,
            conflicts = checks.Where(c => !c.StillFits).Select(c => new
            {
                step = c.Step,
                op = c.Op,
                reason = c.Reason,
                changed = c.Changed,
                spans = c.Spans.Select(span => Span(grid, span))
            }).ToList(),
            stillFit = checks.Where(c => c.StillFits).Select(c => c.Step).ToList()
        };
    });

    /// <summary>
    ///     Proposes the steps of a held or stale proposal that still fit as a new proposal, checked as propose_steps with
    ///     skipFailingSteps checks; the old one is withdrawn once the new one is held. A dry run holds and withdraws nothing.
    /// </summary>
    public async Task<object> RecheckAsync(string source, RecheckProposalArgs a)
    {
        var dryRun = a.DryRun == true;
        var (oldId, kept, left) = await ui.InvokeAsync(() =>
        {
            var project = McpChartScope.RequireProject(chart);
            var proposal = OwnSteps(source, a.Id);
            var checks = ChartProposalConflicts.Of(proposal.Operations!, project);
            return (proposal.Id, ChartProposalConflicts.StillFitting(proposal.Operations!, checks),
                checks.Where(c => !c.StillFits).Select(c => c.Step).ToList());
        });
        var (grid, verdict) = await propose.ProposeBuiltAsync(source, _ => kept.Count == 0
            ? (null, new ChartProposalRejection(ChartProposalRejectionCodes.NoChange,
                "none of its steps still fits the chart; read the chart again and propose anew"))
            : (kept, null), dryRun, skipFailingSteps: true);
        var withdrawn = verdict.IsHeld && await ui.InvokeAsync(() => host.Supersede(source, oldId, chart.Project));
        return new { replaces = oldId, withdrawn, leftOut = left, proposal = McpProposalTools.Answer(grid, verdict, null) };
    }

    // The client's own propose_steps proposal, held or stale, or a tool error that says what it is instead.
    private ChartProposal OwnSteps(string source, string id)
    {
        var proposal = host.List(source).FirstOrDefault(p => p.Id == id)
            ?? throw new McpToolException($"none of your proposals has the id \"{id}\"; call list_proposals");
        if (proposal.Operations is null)
            throw new McpToolException("only a propose_steps or scratch_to_proposal proposal lists its steps; this one is " + McpProposalTools.Kind(proposal.Kind));
        if (proposal.Status is not (ChartProposalStatus.Held or ChartProposalStatus.Stale))
            throw new McpToolException($"the proposal is {proposal.Status.ToString().ToLowerInvariant()}; only a held or stale one is checked again");
        return proposal;
    }

    // A span as whole measures of one arrangement: the first measure and the last.
    private static object Span(McpGrid grid, ChartOperationSpan span) => new
    {
        arrangement = span.Arrangement.Index,
        arrangementName = span.Arrangement.Name,
        fromMeasure = grid.MeasureOf(span.Start),
        toMeasure = grid.MeasureOf(new FractionalPosition(Math.Max(span.Start.BeatId, span.End.BeatId - 1)))
    };
}
