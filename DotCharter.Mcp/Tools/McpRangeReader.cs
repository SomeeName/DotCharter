using System.Text;
using DotCharter.Tone.Diagnostics;

namespace DotCharter.Mcp.Tools;

/// <summary>
///     <c>get_range</c>: one measure range in one answer. Each part is the page the separate read gives for the same
///     range (<c>get_notes</c> compact, <c>get_hand_shapes</c>, <c>get_anchors</c>, <c>get_chord_templates</c> and
///     <c>get_findings</c>), so the two can never disagree. A range that does not fit one answer is refused with the
///     way on: fewer measures, or the separate reads with their cursors.
/// </summary>
internal sealed class McpRangeReader(McpFindingsTool findings, IUiDispatcher ui, IMcpOpenChart chart)
{
    public async Task<object> ReadAsync(RangeReadArgs a)
    {
        var parts = await ui.InvokeAsync(() =>
        {
            var range = new RangeArgs(a.Arrangement, a.ArrangementName, a.FromMeasure, a.ToMeasure, Level: a.Level);
            return new[]
            {
                ("notes", (Dictionary<string, object?>)McpNoteReader.Notes(chart, new NotesArgs(a.Arrangement, a.ArrangementName, a.FromMeasure,
                    a.ToMeasure, Level: a.Level, Compact: true, Techniques: a.Techniques))),
                ("handShapes", (Dictionary<string, object?>)McpChartReader.HandShapes(chart, range)),
                ("anchors", (Dictionary<string, object?>)McpChartReader.Anchors(chart, new AnchorArgs(a.Arrangement, a.ArrangementName, a.FromMeasure, a.ToMeasure, Level: a.Level))),
                ("chordTemplates", (Dictionary<string, object?>)McpChartReader.ChordTemplates(chart,
                    new TemplateArgs(a.Arrangement, a.ArrangementName, FromMeasure: a.FromMeasure, ToMeasure: a.ToMeasure, Level: a.Level)))
            };
        });
        var found = (Dictionary<string, object?>)await findings.ReadAsync(new FindingArgs(a.Arrangement, a.ArrangementName, a.FromMeasure, a.ToMeasure));
        var head = parts[0].Item2;
        if (!Equals(head["revision"], found["revision"]))
            throw new McpToolException("the chart changed while the range was read; read it again");

        var result = new Dictionary<string, object?>
        {
            ["projectId"] = head["projectId"],
            ["arrangement"] = head["arrangement"],
            ["level"] = head["level"],
            ["revision"] = head["revision"],
            ["fromMeasure"] = a.FromMeasure,
            ["toMeasure"] = a.ToMeasure
        };
        foreach (var (name, page) in parts.Append(("findings", found)))
        {
            if (page["nextCursor"] is not null) throw TooBig(a, $"its {name} take more than one page");
            result[name] = page.Single(kv => kv.Key is "notes" or "handShapes" or "anchors" or "templates" or "findings").Value;
        }

        var bytes = Encoding.UTF8.GetByteCount(McpJson.Text(result));
        return bytes > McpPaging.MaxResultBytes ? throw TooBig(a, $"it is {bytes / 1024} KB") : result;
    }

    private static McpToolException TooBig(RangeReadArgs a, string why) => new(
        $"measures {a.FromMeasure} to {a.ToMeasure} do not fit one answer ({why}); read fewer measures, or the separate reads with their cursors");
}

/// <summary>
///     The <c>get_range</c> request: an arrangement, a measure range (1-based, inclusive), the level (the shown one when
///     left out) and, as in compact <c>get_notes</c>, whether the notes carry their set fields (left out: they do).
/// </summary>
internal sealed record RangeReadArgs(
    int Arrangement,
    string ArrangementName,
    int FromMeasure,
    int ToMeasure,
    int? Level = null,
    bool? Techniques = null);
