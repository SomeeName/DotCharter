namespace DotCharter.Mcp.ToolGroups;

/// <summary>
///     Every tool group, in the order the tool list shows them. Each group registers its tools in its own file, so a new
///     tool touches only its group. A new group gets its own file, a row here and a pin file in
///     <c>DotCharter.Tests/Mcp/ToolGroups/</c> named after it.
/// </summary>
internal static class McpToolGroups
{
    public static readonly (string Name, Func<McpToolContext, IEnumerable<McpToolEntry>> Entries)[] All =
    [
        ("session", McpSessionGroup.Entries),
        ("chart-reads", McpChartReadGroup.Entries),
        ("range-reads", McpRangeReadGroup.Entries),
        ("review-reads", McpReviewReadGroup.Entries),
        ("checks", McpCheckGroup.Entries),
        ("tone-reads", McpToneReadGroup.Entries),
        ("project-reads", McpProjectReadGroup.Entries),
        ("analysis", McpAnalysisGroup.Entries),
        ("tempo-reads", McpTempoReadGroup.Entries),
        ("proposals", McpProposalGroup.Entries),
        ("tone-proposals", McpToneProposalGroup.Entries),
        ("app-actions", McpAppActionGroup.Entries),
        ("take-back", McpTakeBackGroup.Entries),
        ("scratch", McpScratchGroup.Entries)
    ];

    /// <summary>Every group's tools over one chart, each marked with its group's name.</summary>
    public static List<McpToolEntry> Tools(McpToolContext context) =>
        [.. All.SelectMany(g => g.Entries(context).Select(e => e with { Group = g.Name }))];
}
