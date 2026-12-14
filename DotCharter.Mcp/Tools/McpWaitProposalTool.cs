using DotCharter.Services.Editing.Proposals;

namespace DotCharter.Mcp.Tools;

/// <summary>wait_proposal: the charter's answer on one of this client's proposals, or the state it is in when the wait ends.</summary>
internal sealed class McpWaitProposalTool(ChartProposalHost host)
{
    private const int DefaultSeconds = 60;
    private const int MaxSeconds = 600;

    public async Task<object> WaitAsync(string source, WaitProposalArgs a)
    {
        var seconds = Math.Clamp(a.TimeoutSeconds ?? DefaultSeconds, 1, MaxSeconds);
        var p = await host.WaitAnsweredAsync(source, a.Id, TimeSpan.FromSeconds(seconds));
        if (p is null) return new { id = a.Id, state = "unknown", answered = false, reason = "none of your proposals has that id; call list_proposals" };
        var answered = p.Status is ChartProposalStatus.Applied or ChartProposalStatus.Rejected or ChartProposalStatus.Withdrawn;
        return new
        {
            id = p.Id,
            state = p.Status.ToString().ToLowerInvariant(),
            answered,
            appliedRevision = p.AppliedRevision,
            reason = p.Status == ChartProposalStatus.Rejected ? p.Reason : null,
            partial = Partial(p),
            staleReason = p.StaleReason,
            @base = p.BaseId,
            waitingFor = p.Status == ChartProposalStatus.Held ? host.WaitingForBase(p.Id) : null
        };
    }

    /// <summary>
    ///     For a proposal the charter accepted in part: the 1-based steps that went in and the ones left out with the
    ///     charter's note; null otherwise, so the answer leaves it out.
    /// </summary>
    internal static object? Partial(ChartProposal p) => p.Partial is { } part
        ? new { landed = part.Landed, dropped = part.Dropped.Select(d => new { step = d.Step, op = d.Op, note = d.Note }).ToList() }
        : null;
}
