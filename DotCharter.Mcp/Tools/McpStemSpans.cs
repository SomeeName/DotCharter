namespace DotCharter.Mcp.Tools;

/// <summary>One stretch a stem tool summarises: a section or phrase (or the bars before the first), its measures and times.</summary>
internal sealed record McpStemSpan(int Index, string Name, int FirstMeasure, int LastMeasure, double StartMs, double EndMs);

/// <summary>One measure of the beat map with the span it belongs to.</summary>
internal sealed record McpStemMeasure(int Measure, int Span, double StartMs, double EndMs);

/// <summary>
///     The measures and sections (or phrases) the stem tools report on, read on the UI thread from the arrangement's
///     markers and the beat map; and the chart's attacks, the times a note or chord is struck.
/// </summary>
internal static class McpStemSpans
{
    /// <summary>The name of the bars before the first marker.</summary>
    public const string BeforeFirst = "(start)";

    /// <summary>The measures from <paramref name="first" /> to <paramref name="last" /> and the spans they fall in.</summary>
    public static (List<McpStemSpan> Spans, List<McpStemMeasure> Measures) Read(McpChartScope scope, bool phrases, int first, int last)
    {
        var grid = scope.Grid;
        if (grid.MeasureCount == 0) throw new McpToolException("the chart has no beat map, so it has no measures to check");
        var markers = phrases
            ? PhraseMarkers.All(scope.Arrangement).Select(p => (p.Position, p.Name)).ToList()
            : [.. scope.Arrangement.EventPoints.Where(e => e.Section.Length > 0).OrderBy(e => e.Position).Select(e => (e.Position, Name: e.Section))];
        var measures = new List<McpStemMeasure>();
        var spans = new List<McpStemSpan>();
        for (var m = first; m <= last; m++)
        {
            var start = grid.Ms(new FractionalPosition(grid.MeasureStartBeat(m)));
            var end = m < grid.MeasureCount ? grid.Ms(new FractionalPosition(grid.MeasureEndBeat(m))) : start + LastLength(grid, m);
            var marker = markers.LastOrDefault(x => grid.MeasureOf(x.Position) <= m);
            var name = marker.Name is { Length: > 0 } n ? n : BeforeFirst;
            var startsNew = spans.Count == 0 || markers.Any(x => grid.MeasureOf(x.Position) == m);
            if (startsNew) spans.Add(new McpStemSpan(spans.Count, name, m, m, start, end));
            else spans[^1] = spans[^1] with { LastMeasure = m, EndMs = end };
            measures.Add(new McpStemMeasure(m, spans.Count - 1, start, end));
        }

        return (spans, measures);
    }

    /// <summary>The chart's attack times in ms, in order: every note and chord that is struck (not a tied end or a hammer-on).</summary>
    public static List<double> Attacks(McpChartScope scope)
    {
        var sounds = scope.Level.Notes.Select(n => (n.Position, n.StringIndex, n.LinkNext, Legato: n.Hopo != HopoType.None))
            .Concat(scope.Level.Chords.SelectMany(c => c.ChordNotes.Select(n => (c.Position, n.StringIndex, n.LinkNext, Legato: n.Hopo != HopoType.None))))
            .OrderBy(s => s.Position).ThenBy(s => s.StringIndex).ToList();
        var linked = new Dictionary<int, bool>();
        var times = new SortedSet<double>();
        foreach (var s in sounds)
        {
            var tied = linked.TryGetValue(s.StringIndex, out var link) && link;
            linked[s.StringIndex] = s.LinkNext;
            if (!tied && !s.Legato) times.Add(scope.Grid.Ms(s.Position));
        }

        return [.. times];
    }

    // The last measure has no next one to end on: it is as long as the measure before it (or 2 s on a one-measure map).
    private static double LastLength(McpGrid grid, int measure) =>
        measure > 1
            ? grid.Ms(new FractionalPosition(grid.MeasureStartBeat(measure))) - grid.Ms(new FractionalPosition(grid.MeasureStartBeat(measure - 1)))
            : 2000;
}
