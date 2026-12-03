using System.Globalization;
using DotCharter.Services.Editing.Proposals;

namespace DotCharter.Mcp.Tools;

/// <summary>
///     The read tools' projections of the open chart. Each runs on the UI thread and returns a
///     bounded page; positions are <see cref="McpPosition" />, and every result carries the
///     arrangement's revision and the project id.
/// </summary>
internal static class McpChartReader
{
    public static object Project(IMcpOpenChart chart)
    {
        var project = McpChartScope.RequireProject(chart);
        var grid = new McpGrid(project.Beats);
        var arrangements = project.Arrangements.Select((a, i) => new
        {
            index = i,
            name = a.Name,
            type = a.ArrangementType.ToString(),
            strings = ChartSoundFacts.StringCount(a),
            tuning = a.Tuning,
            capo = a.Capo,
            revision = a.GetRevision(),
            levels = a.Levels.Count,
            shownLevel = chart.ShownLevel(a),
            notes = a.Levels.Sum(l => l.Notes.Count),
            chords = a.Levels.Sum(l => l.Chords.Count)
        }).ToList();
        return new
        {
            projectId = project.ProjectId,
            title = project.Chart.SongName,
            artist = project.Chart.Artist,
            lengthMs = project.Beats.Count == 0 ? 0 : Math.Round(project.Beats[^1].Time, 1),
            measures = grid.MeasureCount,
            arrangements
        };
    }

    public static object Beats(IMcpOpenChart chart, BeatsArgs args)
    {
        var scope = McpChartScope.Open(chart, args.Arrangement, args.ArrangementName, null);
        var (first, last) = scope.Measures(args.FromMeasure, args.ToMeasure);
        var beats = scope.Project.Beats;
        var measures = new List<object>();
        for (var m = first; m <= Math.Min(last, scope.Grid.MeasureCount); m++)
        {
            var start = scope.Grid.MeasureStartBeat(m);
            var head = beats[start];
            measures.Add(new
            {
                measure = m,
                startMs = Math.Round(head.Time, 1),
                timeSignature = string.Create(CultureInfo.InvariantCulture, $"{head.BeatsInMeasure}/{head.NoteDenominator}"),
                bpm = Math.Round(head.Bpm, 3),
                beatMs = Enumerable.Range(start, scope.Grid.MeasureEndBeat(m) - start).Select(b => Math.Round(beats[b].Time, 1)).ToList()
            });
        }

        return Paged(scope, "measures", McpPaging.Take(measures, args.Cursor, scope.Revision, McpPaging.MaxItems));
    }

    public static object Structure(IMcpOpenChart chart, StructureArgs args)
    {
        var scope = McpChartScope.Open(chart, args.Arrangement, args.ArrangementName, null);
        var points = scope.Arrangement.EventPoints.OrderBy(e => e.Position).ToList();
        var rows = Markers(scope, [.. points.Where(e => e.Section.Length > 0).Select(e => (e.Position, e.Section))], "section")
            .Concat(Markers(scope, [.. points.Where(e => e.Phrase.Length > 0).Select(e => (e.Position, e.Phrase))], "phrase"))
            .ToList();
        return Paged(scope, "markers", McpPaging.Take(rows, args.Cursor, scope.Revision, McpPaging.MaxItems));
    }

    public static object Sounds(IMcpOpenChart chart, RangeArgs args)
    {
        var scope = McpChartScope.Open(chart, args.Arrangement, args.ArrangementName, args.Level);
        var inRange = scope.Range(args.FromMeasure, args.ToMeasure, args.FromMs, args.ToMs);
        var strings = ChartSoundFacts.StringCount(scope.Arrangement);
        var templates = scope.Arrangement.ChordTemplates.GroupBy(t => t.Id).ToDictionary(g => g.Key, g => g.First());
        var rows = scope.Level.Notes.Where(n => inRange.Contains(n.Position)).Select(n => (n.Position, n.StringIndex, Row: Note(scope, n)))
            .Concat(scope.Level.Chords.Where(c => inRange.Contains(c.Position))
                .Select(c => (c.Position, StringIndex: -1, Row: Chord(scope, c, templates, strings))))
            .OrderBy(r => r.Position).ThenBy(r => r.StringIndex)
            .Select(r => r.Row)
            .ToList();
        return Paged(scope, "sounds", McpPaging.Take(rows, args.Cursor, scope.Revision, McpPaging.MaxSounds));
    }

    public static object ChordTemplates(IMcpOpenChart chart, TemplateArgs args)
    {
        var scope = McpChartScope.Open(chart, args.Arrangement, args.ArrangementName, null);
        var strings = ChartSoundFacts.StringCount(scope.Arrangement);
        var uses = scope.Arrangement.Levels.SelectMany(l => l.Chords).GroupBy(c => c.TemplateId).ToDictionary(g => g.Key, g => g.Count());
        var wanted = args.Ids is null ? null : new HashSet<int>(args.Ids);
        var rows = scope.Arrangement.ChordTemplates.Where(t => wanted is null || wanted.Contains(t.Id)).Select(t => (object)new
        {
            id = t.Id,
            frets = ChartSoundFacts.FretArray(t, strings),
            fingers = ChartSoundFacts.FingerArray(t, strings),
            name = t.Name,
            displayName = t.GetDisplayName(),
            arpeggio = t.IsArpeggio,
            useCount = uses.GetValueOrDefault(t.Id)
        }).ToList();
        return Paged(scope, "templates", McpPaging.Take(rows, args.Cursor, scope.Revision, McpPaging.MaxItems));
    }

    public static object Anchors(IMcpOpenChart chart, RangeArgs args)
    {
        var scope = McpChartScope.Open(chart, args.Arrangement, args.ArrangementName, args.Level);
        var inRange = scope.Range(args.FromMeasure, args.ToMeasure, args.FromMs, args.ToMs);
        var rows = scope.Level.Anchors.Where(a => inRange.Contains(a.Position)).OrderBy(a => a.Position)
            .Select(a => (object)new { position = scope.Pos(a.Position), fret = a.Fret, width = a.Width }).ToList();
        return Paged(scope, "anchors", McpPaging.Take(rows, args.Cursor, scope.Revision, McpPaging.MaxItems));
    }

    public static object HandShapes(IMcpOpenChart chart, RangeArgs args)
    {
        var scope = McpChartScope.Open(chart, args.Arrangement, args.ArrangementName, args.Level);
        var inRange = scope.Range(args.FromMeasure, args.ToMeasure, args.FromMs, args.ToMs);
        var templates = scope.Arrangement.ChordTemplates.GroupBy(t => t.Id).ToDictionary(g => g.Key, g => g.First());
        var rows = scope.Level.HandShapes.Where(h => inRange.Contains(h.Position)).OrderBy(h => h.Position)
            .Select(h => (object)new
            {
                start = scope.Pos(h.Position),
                end = scope.Pos(h.EndPosition),
                templateId = h.TemplateId,
                arpeggio = templates.TryGetValue(h.TemplateId, out var t) && t.IsArpeggio
            }).ToList();
        return Paged(scope, "handShapes", McpPaging.Take(rows, args.Cursor, scope.Revision, McpPaging.MaxItems));
    }

    /// <summary>The page with the scope's identity around it.</summary>
    public static Dictionary<string, object?> Paged<T>(McpChartScope scope, string name, McpPage<T> page) => new()
    {
        ["projectId"] = scope.Project.ProjectId,
        ["arrangement"] = scope.ArrangementIndex,
        ["level"] = scope.LevelIndex,
        ["revision"] = scope.Revision,
        ["total"] = page.Total,
        [name] = page.Items,
        ["nextCursor"] = page.NextCursor
    };

    private static IEnumerable<object> Markers(McpChartScope scope, List<(FractionalPosition Position, string Name)> markers, string kind)
    {
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < markers.Count; i++)
        {
            var (position, name) = markers[i];
            seen[name] = seen.GetValueOrDefault(name) + 1;
            var end = i + 1 < markers.Count ? scope.Pos(markers[i + 1].Position) : null;
            yield return new { kind, name, start = scope.Pos(position), end, iteration = seen[name] };
        }
    }

    private static object Note(McpChartScope scope, GuitarNote n) => new
    {
        type = "note",
        position = scope.Pos(n.Position),
        @string = n.StringIndex,
        fret = n.Fret,
        sustainMs = Sustain(scope, n.Position, n.Sustain),
        techniques = Techniques(n),
        slideTo = n.SlideTo,
        linkNext = n.LinkNext ? true : (bool?)null
    };

    private static object Chord(McpChartScope scope, Chord c, Dictionary<int, ChordTemplate> templates, int strings)
    {
        templates.TryGetValue(c.TemplateId, out var template);
        return new
        {
            type = "chord",
            position = scope.Pos(c.Position),
            templateId = c.TemplateId,
            frets = template is null ? null : ChartSoundFacts.FretArray(template, strings),
            fingers = template is null ? null : ChartSoundFacts.FingerArray(template, strings),
            name = template?.Name,
            handShape = scope.Level.HandShapes.Any(h => h.Covers(c.Position)),
            sustainMs = Sustain(scope, c.Position, c.GetMaxSustain())
        };
    }

    private static double? Sustain(McpChartScope scope, FractionalPosition position, FractionalPosition sustain) =>
        sustain == FractionalPosition.Zero ? null : Math.Round(scope.Grid.Ms(position + sustain) - scope.Grid.Ms(position), 1);

    private static List<string>? Techniques(GuitarNote n)
    {
        var list = new List<string>();
        if (n.Hopo != HopoType.None) list.Add(JsonName(n.Hopo.ToString()));
        if (n.Mute != MuteType.None) list.Add(n.Mute == MuteType.Palm ? "palmMute" : "fretHandMute");
        if (n.Harmonic != HarmonicType.None) list.Add(n.Harmonic == HarmonicType.Pinch ? "pinchHarmonic" : "harmonic");
        if (n.BendValues.Count > 0) list.Add("bend");
        if (n.Vibrato) list.Add("vibrato");
        if (n.Tremolo) list.Add("tremolo");
        if (n.Accent) list.Add("accent");
        if (n.UnpitchedSlide) list.Add("unpitchedSlide");
        return list.Count == 0 ? null : list;
    }

    private static string JsonName(string name) => char.ToLowerInvariant(name[0]) + name[1..];
}
