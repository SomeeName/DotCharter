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
            subtype = a.Subtype.ToString(),
            tuning = a.Tuning,
            tuningOffsets = a.TuningPitches.Select(t => t.Step).ToArray(),
            capo = a.Capo,
            centOffset = a.CentOffset,
            revision = a.GetRevision(),
            levels = a.Levels.Count,
            shownLevel = chart.ShownLevel(a),
            notes = a.Levels.Sum(l => l.Notes.Count),
            chords = a.Levels.Sum(l => l.Chords.Count)
        }).ToList();
        return new
        {
            projectId = project.ProjectId,
            projectRevision = project.GetRevision(),
            title = project.Chart.SongName,
            artist = project.Chart.Artist,
            lengthMs = project.Beats.Count == 0 ? 0 : Math.Round(project.Beats[^1].Time, 1),
            measures = grid.MeasureCount,
            audioLengthMs = Math.Round(chart.AudioLengthMs, 1),
            leadingSilenceMs = Math.Round(project.Chart.MainAudioOffsetAdded, 1),
            firstMeasureMs = grid.MeasureCount == 0 ? (double?)null : Math.Round(project.Beats[grid.MeasureStartBeat(1)].Time, 1),
            firstNoteMs = FirstNoteMs(project),
            beatMapLocked = project.IsBeatMapLocked,
            arrangements
        };
    }

    // The earliest note or chord of any arrangement and level, in milliseconds; null on a chart with none.
    private static double? FirstNoteMs(ChartProject project)
    {
        if (project.Beats.Count == 0) return null;
        var first = project.Arrangements.SelectMany(a => a.Levels)
            .SelectMany(l => l.Notes.Select(n => n.Position).Concat(l.Chords.Select(c => c.Position)))
            .DefaultIfEmpty(FractionalPosition.Zero)
            .Min();
        return project.Arrangements.Any(a => a.Levels.Any(l => l.Notes.Count + l.Chords.Count > 0))
            ? Math.Round(first.GetPositionMs(project.Beats), 1)
            : null;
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
                beatMs = Enumerable.Range(start, scope.Grid.MeasureEndBeat(m) - start).Select(b => Math.Round(beats[b].Time, 1)).ToList(),
                // Per beat, for the beat steps: the tempo each beat sets, and which beats (1-based) are anchors.
                beatBpm = Enumerable.Range(start, scope.Grid.MeasureEndBeat(m) - start).Select(b => Math.Round(beats[b].Bpm, 3)).ToList(),
                anchors = Enumerable.Range(start, scope.Grid.MeasureEndBeat(m) - start).Where(b => beats[b].IsAnchor).Select(b => b - start + 1).ToList()
            });
        }

        return Paged(scope, "measures", measures, args.Cursor, McpPaging.MaxItems);
    }

    public static object Structure(IMcpOpenChart chart, StructureArgs args)
    {
        var scope = McpChartScope.Open(chart, args.Arrangement, args.ArrangementName, null);
        var points = scope.Arrangement.EventPoints.OrderBy(e => e.Position).ToList();
        var rows = Markers(scope, [.. points.Where(e => e.Section.Length > 0).Select(e => (e.Position, e.Section))], "section", args.Compact)
            .Concat(Markers(scope, [.. points.Where(e => e.Phrase.Length > 0).Select(e => (e.Position, e.Phrase))], "phrase", args.Compact))
            .ToList();
        return Paged(scope, "markers", rows, args.Cursor, McpPaging.MaxItems);
    }

    public static object Events(IMcpOpenChart chart, EventsArgs args)
    {
        var scope = McpChartScope.Open(chart, args.Arrangement, args.ArrangementName, null);
        var inRange = scope.Range(args.FromMeasure, args.ToMeasure, args.FromMs, args.ToMs);
        var rows = scope.Arrangement.EventPoints.Where(e => inRange.Contains(e.Position)).OrderBy(e => e.Position)
            .Select(e => (object)new
            {
                position = scope.Pos(e.Position),
                section = e.Section,
                phrase = e.Phrase,
                events = RsEventCatalog.Parse(e.Events)
            }).ToList();
        return Paged(scope, "events", rows, args.Cursor, McpPaging.MaxItems);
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
        return Paged(scope, "sounds", rows, args.Cursor, McpPaging.MaxSounds);
    }

    /// <summary>
    ///     The chord templates: with a range, only those a chord or hand shape there uses (on the level). Each lists the
    ///     starts of the hand shapes holding it (in the range, on the level) and counts chords and hand shapes on every level.
    /// </summary>
    public static object ChordTemplates(IMcpOpenChart chart, TemplateArgs args)
    {
        var scope = McpChartScope.Open(chart, args.Arrangement, args.ArrangementName, args.Level);
        var strings = ChartSoundFacts.StringCount(scope.Arrangement);
        var inRange = scope.Range(args.FromMeasure, args.ToMeasure, args.FromMs, args.ToMs);
        var ranged = args.FromMeasure is not null || args.ToMeasure is not null || args.FromMs is not null || args.ToMs is not null;
        var uses = scope.Arrangement.Levels.SelectMany(l => l.Chords.Select(c => c.TemplateId).Concat(l.HandShapes.Select(h => h.TemplateId)))
            .GroupBy(id => id).ToDictionary(g => g.Key, g => g.Count());
        var shapes = scope.Level.HandShapes.Where(h => inRange.Contains(h.Position)).OrderBy(h => h.Position)
            .GroupBy(h => h.TemplateId).ToDictionary(g => g.Key, g => g.Select(h => scope.Grid.Spell(h.Position)).ToList());
        var here = ranged ? scope.Level.Chords.Where(c => inRange.Contains(c.Position)).Select(c => c.TemplateId).Concat(shapes.Keys).ToHashSet() : null;
        var wanted = args.Ids is null ? null : new HashSet<int>(args.Ids);
        var rows = scope.Arrangement.ChordTemplates.Where(t => (wanted is null || wanted.Contains(t.Id)) && (here is null || here.Contains(t.Id)))
            .Select(t => (object)new
            {
                id = t.Id,
                frets = ChartSoundFacts.FretArray(t, strings),
                fingers = ChartSoundFacts.FingerArray(t, strings),
                name = t.Name,
                displayName = t.GetDisplayName(),
                arpeggio = t.IsArpeggio,
                useCount = uses.GetValueOrDefault(t.Id),
                handShapes = shapes.GetValueOrDefault(t.Id)
            }).ToList();
        return Paged(scope, "templates", rows, args.Cursor, McpPaging.MaxItems);
    }

    public static object Anchors(IMcpOpenChart chart, AnchorArgs args)
    {
        var scope = McpChartScope.Open(chart, args.Arrangement, args.ArrangementName, args.Level);
        var inRange = scope.Range(args.FromMeasure, args.ToMeasure, args.FromMs, args.ToMs);
        var ordered = scope.Level.Anchors.OrderBy(a => a.Position).ToList();
        var rows = args.Compact
            ? ordered.Select((a, i) => (Anchor: a, Previous: i > 0 ? ordered[i - 1].Width : (int?)null)).Where(r => inRange.Contains(r.Anchor.Position))
                .Select(r => (object)new { at = scope.Grid.Spell(r.Anchor.Position), f = r.Anchor.Fret, w = r.Previous == r.Anchor.Width ? (int?)null : r.Anchor.Width }).ToList()
            : ordered.Where(a => inRange.Contains(a.Position))
                .Select(a => (object)new { position = scope.Pos(a.Position), fret = a.Fret, width = a.Width }).ToList();
        return Paged(scope, "anchors", rows, args.Cursor, McpPaging.MaxItems);
    }

    public static object HandShapes(IMcpOpenChart chart, RangeArgs args)
    {
        var scope = McpChartScope.Open(chart, args.Arrangement, args.ArrangementName, args.Level);
        var inRange = scope.Range(args.FromMeasure, args.ToMeasure, args.FromMs, args.ToMs);
        var templates = scope.Arrangement.ChordTemplates.GroupBy(t => t.Id).ToDictionary(g => g.Key, g => g.First());
        var strings = ChartSoundFacts.StringCount(scope.Arrangement);
        var rows = scope.Level.HandShapes.Where(h => inRange.Contains(h.Position)).OrderBy(h => h.Position)
            .Select(h => (object)new
            {
                start = scope.Pos(h.Position),
                end = scope.Pos(h.EndPosition),
                templateId = h.TemplateId,
                arpeggio = templates.TryGetValue(h.TemplateId, out var t) && t.IsArpeggio,
                frets = t is null ? null : ChartSoundFacts.FretArray(t, strings),
                fingers = t is null ? null : ChartSoundFacts.FingerArray(t, strings),
                name = t?.Name
            }).ToList();
        return Paged(scope, "handShapes", rows, args.Cursor, McpPaging.MaxItems);
    }

    /// <summary>One page of <paramref name="rows" /> with the scope's identity around it.</summary>
    public static Dictionary<string, object?> Paged<T>(McpChartScope scope, string name, IReadOnlyList<T> rows, string? cursor, int max) =>
        McpPaging.Page(new()
        {
            ["projectId"] = scope.Project.ProjectId,
            ["arrangement"] = scope.ArrangementIndex,
            ["level"] = scope.LevelIndex,
            ["revision"] = scope.Revision
        }, name, rows, cursor, max);

    private static IEnumerable<object> Markers(McpChartScope scope, List<(FractionalPosition Position, string Name)> markers, string kind, bool compact)
    {
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < markers.Count; i++)
        {
            var (position, name) = markers[i];
            seen[name] = seen.GetValueOrDefault(name) + 1;
            if (compact)
            {
                yield return new { at = scope.Grid.Spell(position), k = kind[0].ToString(), name, i = seen[name] };
                continue;
            }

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
        if (n.Staccato) list.Add("staccato");
        if (n.PickScrape) list.Add("pickScrape");
        if (n.SlideIn != SlideInDirection.None) list.Add(n.SlideIn == SlideInDirection.FromBelow ? "slideInFromBelow" : "slideInFromAbove");
        if (n.LeftHandTap) list.Add("leftHandTap");
        if (n.UnpitchedSlide) list.Add("unpitchedSlide");
        return list.Count == 0 ? null : list;
    }

    private static string JsonName(string name) => char.ToLowerInvariant(name[0]) + name[1..];
}
