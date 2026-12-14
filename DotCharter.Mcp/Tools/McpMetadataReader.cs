using DotCharter.Services.Export.Audio;
using DotCharter.Services.State;

namespace DotCharter.Mcp.Tools;

/// <summary>The song-metadata, show-light and audio-check read tools, for the steps that change them. Runs on the UI thread.</summary>
internal static class McpMetadataReader
{
    /// <summary>The metadata the Song metadata dialog edits, the preview start, and whether the project holds show lights.</summary>
    public static object Metadata(IMcpOpenChart chart)
    {
        var project = McpChartScope.RequireProject(chart);
        var c = project.Chart;
        return new
        {
            projectId = project.ProjectId,
            projectRevision = project.GetRevision(),
            title = c.SongName,
            artist = c.Artist,
            album = c.AlbumName,
            year = c.AlbumYear,
            previewStart = PreviewStartTime.Format(c.PreviewStartMs),
            previewStartMs = c.PreviewStartMs,
            charter = c.Charter,
            genre = c.Genre,
            version = c.Version,
            japaneseArtist = c.JapaneseArtist,
            japaneseTitle = c.JapaneseTitle,
            artistSort = c.ArtistSort,
            titleSort = c.TitleSort,
            albumSort = c.AlbumSort,
            dlcKey = c.DlcKey,
            showlights = project.Showlights.Count,
            audioLengthMs = chart.AudioLengthMs
        };
    }

    /// <summary>
    ///     The project's show lights in list order: index (what the moveShowlight and removeShowlight steps name), type, lane,
    ///     colour, grid position and ms, plus the audio end and the last beat, which the D12 and D130 checks measure against,
    ///     and the type names the addShowlight step takes.
    /// </summary>
    public static object Showlights(IMcpOpenChart chart)
    {
        var project = McpChartScope.RequireProject(chart);
        var beats = project.Beats;
        var grid = new McpGrid(beats);
        return new
        {
            projectId = project.ProjectId,
            projectRevision = project.GetRevision(),
            audioEndMs = chart.AudioLengthMs > 0 ? Math.Round(chart.AudioLengthMs, 1) : (double?)null,
            lastBeatMs = beats.Count == 0 ? (double?)null : Math.Round(beats[^1].Time, 1),
            showlights = project.Showlights.Select((light, i) =>
            {
                var known = ShowlightCatalog.TryGetDefinition(light.Type, light.Note, out var definition);
                var ms = light.GetTimeMs(beats);
                return new
                {
                    index = i,
                    type = known ? definition.Type : light.Type,
                    lane = known ? definition.Lane.ToString().ToLowerInvariant() : null,
                    colour = known ? definition.DisplayName : null,
                    at = grid.SpellMs(ms),
                    ms = Math.Round(ms, 1),
                    afterLastBeat = beats.Count > 0 && light.Position > new FractionalPosition(beats.Count - 1)
                };
            }).ToList(),
            types = ShowlightCatalog.AllDefinitions.Select(d => d.Type).ToList()
        };
    }

    /// <summary>
    ///     The project's annotations in list order: index (what the annotation steps of propose_steps name), time in ms,
    ///     the measure and grid position nearest it, kind, text and whether it is resolved.
    /// </summary>
    public static object Annotations(IMcpOpenChart chart)
    {
        var project = McpChartScope.RequireProject(chart);
        var grid = new McpGrid(project.Beats);
        return new
        {
            projectId = project.ProjectId,
            projectRevision = project.GetRevision(),
            annotations = project.Annotations.Select((a, i) => new
            {
                index = i,
                at = grid.SpellMs(a.TimeMs),
                ms = Math.Round(a.TimeMs, 1),
                measure = grid.MeasureCount == 0 ? (int?)null : grid.MeasureAtMs(a.TimeMs),
                kind = a.Kind.ToString().ToLowerInvariant(),
                text = a.Text,
                resolved = a.Resolved
            }).ToList()
        };
    }

    /// <summary>The project's bookmarks by slot (0 to 9): time as measure.beat (the nearest grid point) and in ms, and the measure it falls in.</summary>
    public static object Bookmarks(IMcpOpenChart chart)
    {
        var project = McpChartScope.RequireProject(chart);
        var grid = new McpGrid(project.Beats);
        return new
        {
            projectId = project.ProjectId,
            projectRevision = project.GetRevision(),
            slots = SetBookmarkAction.SlotCount,
            bookmarks = project.Bookmarks.OrderBy(b => b.Index).Select(b => new
            {
                slot = b.Index,
                at = grid.SpellMs(b.Time),
                ms = Math.Round(b.Time, 1),
                measure = grid.MeasureCount == 0 ? (int?)null : grid.MeasureAtMs(b.Time)
            }).ToList()
        };
    }

    /// <summary>The unchecked audio check spots (D110) of an arrangement in time order, as the Issues tab lists them.</summary>
    public static object AudioCheckSpots(IMcpOpenChart chart, StructureArgs args)
    {
        var scope = McpChartScope.Open(chart, args.Arrangement, args.ArrangementName, null);
        var rows = scope.Arrangement.AudioCheckSpots.OrderBy(s => s.Position).Select((s, i) =>
        {
            var at = scope.Pos(s.Position);
            return new { index = i, at = at.At, ms = at.Ms, reason = s.Reason.ToString() };
        }).ToList();
        var page = McpPaging.Take(rows, args.Cursor, McpPaging.MaxItems);
        return new
        {
            projectId = scope.Project.ProjectId,
            revision = scope.Revision,
            spots = page.Items,
            total = page.Total,
            nextCursor = page.NextCursor
        };
    }
}
