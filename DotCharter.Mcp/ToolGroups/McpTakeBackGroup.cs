using DotCharter.Mcp.Tools;
using static DotCharter.Mcp.McpToolEntry;

namespace DotCharter.Mcp.ToolGroups;

/// <summary>Taking a proposal back: a revert of an applied one, or withdrawing a held one.</summary>
internal static class McpTakeBackGroup
{
    public static IEnumerable<McpToolEntry> Entries(McpToolContext c)
    {
        var propose = c.Propose;
        return
        [
            Write<RevertArgs>("revert_proposal", "Hold a revert of your applied proposal id for the charter to apply.",
                (a, source) => propose.RevertAsync(source, a)),
            Write<WithdrawArgs>("withdraw_proposal", "Take back one of your proposals that is still waiting for review.",
                (a, source) => propose.WithdrawAsync(source, a))
        ];
    }
}
