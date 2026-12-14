using System.Globalization;
using System.Text;
using System.Text.Json;
using DotCharter.Services.Editing.Proposals;

namespace DotCharter.Mcp.Tools;

/// <summary>
///     <c>get_measure_view</c>: a few measures as text, the way a charter reads them. Per measure: its time signature
///     and start, the anchor in force and the ones set inside it, each hand shape it holds with grip and fingers, then
///     the notes and chords in time order. The note lines are made from the compact <c>get_notes</c> rows; frets and
///     fingers run from the lowest string up, <c>x</c> for an unplayed string and <c>-</c> for no finger.
/// </summary>
internal static class McpMeasureView
{
    /// <summary>The most measures one view shows.</summary>
    public const int MaxMeasures = 4;

    public static object View(IMcpOpenChart chart, MeasureViewArgs args)
    {
        var scope = McpChartScope.Open(chart, args.Arrangement, args.ArrangementName, args.Level);
        var (first, last) = scope.Measures(args.FromMeasure, args.ToMeasure ?? args.FromMeasure);
        if (last - first + 1 > MaxMeasures)
            throw new McpToolException(string.Create(CultureInfo.InvariantCulture, $"one view shows at most {MaxMeasures} measures; ask for fewer"));
        var templates = scope.Arrangement.ChordTemplates.GroupBy(t => t.Id).ToDictionary(g => g.Key, g => g.First());
        var blocks = Enumerable.Range(first, Math.Min(last, scope.Grid.MeasureCount) - first + 1)
            .Select(m => Measure(chart, args, scope, templates, m));
        return new Dictionary<string, object?>
        {
            ["projectId"] = scope.Project.ProjectId,
            ["arrangement"] = scope.ArrangementIndex,
            ["level"] = scope.LevelIndex,
            ["revision"] = scope.Revision,
            ["text"] = string.Join("\n\n", blocks)
        };
    }

    private static string Measure(IMcpOpenChart chart, MeasureViewArgs args, McpChartScope scope, Dictionary<int, ChordTemplate> templates, int m)
    {
        var grid = scope.Grid;
        var start = new FractionalPosition(grid.MeasureStartBeat(m));
        var end = new FractionalPosition(grid.MeasureEndBeat(m));
        var head = scope.Project.Beats[start.BeatId];
        var text = new StringBuilder();
        text.Append(CultureInfo.InvariantCulture, $"measure {m}: {head.BeatsInMeasure}/{head.NoteDenominator}, starts {grid.Ms(start):0.0} ms");

        var anchors = scope.Level.Anchors.OrderBy(a => a.Position).ToList();
        var held = anchors.LastOrDefault(a => a.Position <= start);
        foreach (var anchor in anchors.Where(a => a == held || (a.Position > start && a.Position < end)))
            text.Append(CultureInfo.InvariantCulture, $"\nanchor {grid.Spell(anchor.Position)}{Before(anchor.Position, start)}: fret {anchor.Fret}, width {anchor.Width}");

        var strings = ChartSoundFacts.StringCount(scope.Arrangement);
        foreach (var shape in scope.Level.HandShapes.Where(h => h.Position < end && h.EndPosition > start).OrderBy(h => h.Position))
        {
            text.Append(CultureInfo.InvariantCulture, $"\nhand shape {grid.Spell(shape.Position)} to {grid.Spell(shape.EndPosition)}{Before(shape.Position, start)}: ");
            text.Append(templates.TryGetValue(shape.TemplateId, out var t)
                ? $"{Name(t, shape.TemplateId)}, grip {Frets(ChartSoundFacts.FretArray(t, strings))}, fingers {Fingers(ChartSoundFacts.FingerArray(t, strings))}"
                : string.Create(CultureInfo.InvariantCulture, $"template {shape.TemplateId}, which the arrangement does not have"));
        }

        var page = (Dictionary<string, object?>)McpNoteReader.Notes(chart,
            new NotesArgs(args.Arrangement, args.ArrangementName, m, m, Level: scope.LevelIndex, Compact: true));
        if (page["nextCursor"] is not null)
            throw new McpToolException(string.Create(CultureInfo.InvariantCulture, $"measure {m} holds more sounds than one view shows; read it with get_notes"));
        foreach (var row in (IEnumerable<object>)page["notes"]!)
            text.Append('\n').Append(Sound(JsonSerializer.SerializeToElement(row, McpJson.Options), templates, strings));
        if (args.Fingering == true) AppendFingering(text, scope, anchors, start, end);
        return text.ToString();
    }

    // The per-bar fingering review: each single note with the anchor in force, the finger it gets (its own, or
    // the one the anchor implies) and whether it falls outside the anchor's span.
    private static void AppendFingering(StringBuilder text, McpChartScope scope, List<FretAnchor> anchors, FractionalPosition start,
        FractionalPosition end)
    {
        var notes = scope.Level.Notes.Where(n => n.Position >= start && n.Position < end).OrderBy(n => n.Position).ThenBy(n => n.StringIndex).ToList();
        text.Append(CultureInfo.InvariantCulture, $"\nfingering: {notes.Count} single notes");
        foreach (var note in notes)
        {
            var anchor = anchors.LastOrDefault(a => a.Position <= note.Position);
            text.Append(CultureInfo.InvariantCulture, $"\n  {scope.Grid.Spell(note.Position)} string {note.StringIndex} fret {note.Fret}: ");
            text.Append(FingerText(note, anchor));
        }
    }

    internal static string FingerText(GuitarNote note, FretAnchor? anchor)
    {
        if (note.Fret == 0) return "open";
        if (anchor is null) return note.LeftHandFinger >= 0 ? $"finger {note.LeftHandFinger} (set), no anchor" : "no anchor";
        var width = Math.Max(1, anchor.Width);
        var span = string.Create(CultureInfo.InvariantCulture, $"anchor {anchor.Fret} width {width}");
        var offset = note.Fret - anchor.Fret;
        if (offset < 0 || offset >= width) return $"OUTSIDE {span}";
        var finger = note.LeftHandFinger >= 0 ? note.LeftHandFinger : width <= 4 ? offset + 1 : offset == width - 1 ? 4 : Math.Min(offset + 1, 3);
        return string.Create(CultureInfo.InvariantCulture, $"finger {finger}{(note.LeftHandFinger >= 0 ? " (set)" : "")}, {span}");
    }

    private static string Sound(JsonElement row, Dictionary<int, ChordTemplate> templates, int strings)
    {
        var at = row.GetProperty("at").GetString();
        if (row.TryGetProperty("s", out var s))
            return string.Create(CultureInfo.InvariantCulture, $"{at} note string {s.GetInt32()} fret {row.GetProperty("f").GetInt32()}{Techniques(row)}");

        var id = row.GetProperty("c").GetInt32();
        var frets = Enumerable.Repeat(-1, strings).ToArray();
        var extra = new List<string>();
        foreach (var pair in row.GetProperty("n").EnumerateArray())
        {
            var (index, fret) = (pair[0].GetInt32(), pair[1].GetInt32());
            if (index >= 0 && index < strings) frets[index] = fret;
            if (pair.GetArrayLength() > 2) extra.Add(string.Create(CultureInfo.InvariantCulture, $"string {index}: {Fields(pair[2])}"));
        }

        var name = templates.TryGetValue(id, out var t) ? Name(t, id) : string.Create(CultureInfo.InvariantCulture, $"template {id}");
        var notes = extra.Count == 0 ? "" : $" [{string.Join("; ", extra)}]";
        return $"{at} chord {name}: {Frets(frets)}{notes}{Techniques(row)}";
    }

    private static string Techniques(JsonElement row) => row.TryGetProperty("t", out var t) ? $" ({Fields(t)})" : "";

    private static string Fields(JsonElement set) => string.Join(", ", set.EnumerateObject().Select(p => p.Value.ValueKind switch
    {
        JsonValueKind.True => p.Name,
        JsonValueKind.String => $"{p.Name} {p.Value.GetString()}",
        _ => $"{p.Name} {p.Value.GetRawText()}"
    }));

    private static string Name(ChordTemplate t, int id) =>
        string.Create(CultureInfo.InvariantCulture, $"{(string.IsNullOrEmpty(t.Name) ? "unnamed" : t.Name)} (template {id})");

    private static string Before(FractionalPosition position, FractionalPosition start) => position < start ? " (from before)" : "";

    private static string Frets(IEnumerable<int> frets) =>
        string.Join(' ', frets.Select(f => f < 0 ? "x" : f.ToString(CultureInfo.InvariantCulture)));

    private static string Fingers(IEnumerable<int> fingers) =>
        string.Join(' ', fingers.Select(f => f < 0 ? "-" : f.ToString(CultureInfo.InvariantCulture)));
}

/// <summary>The <c>get_measure_view</c> request: an arrangement, the first measure and the last (that one alone when left out), and the level.</summary>
internal sealed record MeasureViewArgs(int Arrangement, string ArrangementName, int FromMeasure, int? ToMeasure = null, int? Level = null,
    bool? Fingering = null);
