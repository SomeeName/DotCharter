using DotCharter.Mcp.Tools;
using static DotCharter.Mcp.McpToolEntry;

namespace DotCharter.Mcp.ToolGroups;

/// <summary>What the charter is looking at and what the charter changed.</summary>
internal static class McpReviewReadGroup
{
    public static IEnumerable<McpToolEntry> Entries(McpToolContext c)
    {
        var (ui, chart) = (c.Ui, c.Chart);
        var changes = new McpChangesTool(ui, chart, c.Proposals.Revisions);
        return
        [
            Read<NoArgs>("get_selection", "What the charter has selected in the editor (arrangement, level, notes, chords, hand shapes, anchors, markers, tone changes) and the chord, note or hand shape the Inspector shows, with grip and fingers.",
                (_, _) => ui.InvokeAsync(() => McpSelectionReader.Read(chart))),
            Read<ChangesArgs>("get_changes", "What changed after sinceRevision (a projectRevision from get_project, or a proposal's appliedRevision from list_proposals): sounds, hand shapes, anchors, markers, tone changes, chord templates and tones, by position.",
                (a, _) => changes.ReadAsync(a))
        ];
    }
}
