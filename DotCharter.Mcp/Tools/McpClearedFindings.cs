using DotCharter.Services.Editing.Proposals;

namespace DotCharter.Mcp.Tools;

/// <summary>
///     The chart findings a held or checked proposal would clear, shaped for the proposal answers.
/// </summary>
internal static class McpClearedFindings
{
    // The most cleared findings one answer lists.
    private const int MaxCleared = 100;

    // The chart findings a proposal would clear, {code, at, message}; an empty list when it clears none, null for the tone
    // kinds (they have no chart finding check).
    private static IReadOnlyList<ClearedFinding>? ClearedOf(ChartProposal held) => held.Operations?.Cleared ?? held.ClearedFindings;

    public static List<object>? Cleared(McpGrid grid, ChartProposal held) => ClearedOf(held) is not { } cleared ? null :
    [
        .. cleared.Take(MaxCleared).Select(c => (object)new { code = c.Code, at = c.At is { } at ? grid.Spell(at) : null, message = c.Message })
    ];

    public static int? More(ChartProposal held) => ClearedOf(held) is { } c && c.Count > MaxCleared ? c.Count - MaxCleared : null;
}
