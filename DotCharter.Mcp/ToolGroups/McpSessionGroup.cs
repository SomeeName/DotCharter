using DotCharter.Mcp.Tools;
using static DotCharter.Mcp.McpToolEntry;

namespace DotCharter.Mcp.ToolGroups;

/// <summary>Whether the app is alive and idle: ping and wait_idle, both about the live app, never a scratch.</summary>
internal static class McpSessionGroup
{
    public static IEnumerable<McpToolEntry> Entries(McpToolContext c) =>
    [
        // Not timed like the other reads: ping waits only PingWait for the UI thread and answers busy after that.
        Entry<NoArgs>("ping",
            "Whether DotCharter is alive and what it is doing, answered at once even while the app is busy: alive, " +
            "uiResponding, state (idle, busy: a long command or save is running, dialog: a dialog is open and the charter has to close it), " +
            "projectOpen, projectRevision, proposalRun (the tag every proposal id of this app run ends with) and chartingRulesOff (the " +
            "get_charting_rules ids the checker does not enforce because the charter switched them off).",
            true, (_, _) => PingAsync(c), timed: false),
        // Not timed like the reads either: it waits up to its own bound, which may pass the read timeout.
        Entry<WaitIdleArgs>("wait_idle",
            "Wait, at most timeoutMs (15000), until nothing was edited for quietMs (1000) and the app is idle.", true,
            (a, _) => new McpWaitIdleTool(c.Ui, c.LiveChart).WaitAsync(a), timed: false)
    ];

    private static async Task<object> PingAsync(McpToolContext c)
    {
        var (ui, chart, runTag) = (c.Ui, c.LiveChart, c.Proposals.RunTag);
        // App settings, read off the UI thread like get_charting_rules, so a busy app still says which rules are off.
        var rulesOff = McpChartingRules.Off(c.Deps.Config);
        var read = ui.InvokeAsync(() => (Open: chart.Project is not null, Revision: chart.Project?.GetRevision(), chart.State));
        try
        {
            var (open, revision, state) = await read.WaitAsync(c.PingWait());
            return new
            {
                alive = true,
                uiResponding = true,
                state = StateName(state),
                projectOpen = open,
                projectRevision = revision,
                proposalRun = runTag,
                chartingRulesOff = rulesOff
            };
        }
        catch (TimeoutException)
        {
            return new
            {
                alive = true,
                uiResponding = false,
                state = StateName(McpAppState.Busy),
                projectOpen = (bool?)null,
                projectRevision = (long?)null,
                proposalRun = runTag,
                chartingRulesOff = rulesOff
            };
        }
    }

    private static string StateName(McpAppState state) => state switch
    {
        McpAppState.Busy => "busy",
        McpAppState.Dialog => "dialog",
        _ => "idle"
    };
}
