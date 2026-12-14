using DotCharter.Services.Editing.Catalog;

namespace DotCharter.Mcp.Tools;

/// <summary>
///     The riff library's read tool: the per-user riffs the Riff library panel lists, newest first. It reads no chart;
///     the riff steps of <c>propose_steps</c> name a riff by the id listed here.
/// </summary>
internal static class McpRiffReader
{
    /// <summary>Every riff: id, name, what it holds, its length in beats and the arrangement it was captured from.</summary>
    public static object Riffs(IPhraseCatalogService? riffs)
    {
        var library = riffs ?? throw new McpToolException("the riff library cannot be reached");
        return new
        {
            riffs = library.Entries.Select(e => new
            {
                riff = e.Id,
                name = e.Name,
                notes = e.NoteCount,
                chords = e.ChordCount,
                handShapes = e.HandShapeCount,
                anchors = e.AnchorCount,
                lengthBeats = Math.Round(e.LengthInBeats, 3),
                source = new
                {
                    arrangementName = e.Source.ArrangementName,
                    type = e.Source.ArrangementType.ToString(),
                    strings = e.Source.StringCount,
                    tuning = e.Source.TuningNames,
                    tuningOffsets = e.Source.TuningOffsets,
                    capo = e.Source.Capo
                }
            }).ToList()
        };
    }
}
