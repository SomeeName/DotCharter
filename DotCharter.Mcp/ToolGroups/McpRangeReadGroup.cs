using DotCharter.Mcp.Tools;
using static DotCharter.Mcp.McpToolEntry;

namespace DotCharter.Mcp.ToolGroups;

/// <summary>A measure range in one call: the range read, the measure view as text and the measure pictures.</summary>
internal static class McpRangeReadGroup
{
    public static IEnumerable<McpToolEntry> Entries(McpToolContext c)
    {
        var (ui, chart) = (c.Ui, c.Chart);
        var range = new McpRangeReader(c.Findings, ui, chart);
        var render = new McpRenderTool(ui, chart, c.Deps.Images);
        return
        [
            Read<RangeReadArgs>("get_range", "One measure range in one call: compact notes (as get_notes compact), hand shapes, anchors, the chord templates used there and the findings. Too big: read fewer measures.",
                (a, _) => range.ReadAsync(a)),
            Read<MeasureViewArgs>("get_measure_view", $"Up to {McpMeasureView.MaxMeasures} measures as text: the anchor, each hand shape with grip and fingers, then the notes and chords in time order. fingering: true adds each single note's anchor, finger and whether it lies OUTSIDE the anchor's span.",
                (a, _) => ui.InvokeAsync(() => McpMeasureView.View(chart, a))),
            // render_measures is read-only, so timed like the other reads. The server does not page it: its answer is a few
            // paths and sizes for at most MaxMeasures measures, and the images ride beside that text, so a page cut would
            // split nothing worth splitting.
            Read<RenderMeasuresArgs>("render_measures",
                $"Draw measures fromMeasure to toMeasure (at most {McpRenderTool.MaxMeasures}) of one level as the 2D timeline shows them, and with handShape (a start from get_hand_shapes) " +
                "its fingering board, as PNG files; answers their paths and sizes (image: true also sends them).",
                (a, _) => render.RenderAsync(a)) with { Pages = false }
        ];
    }
}
