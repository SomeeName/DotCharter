using DotCharter.Core.Domain.Vocals;
using DotCharter.Services.State;

namespace DotCharter.Mcp.Tools;

/// <summary>The <c>get_lyrics</c> read tool, for the lyric and vocal-track steps. Runs on the UI thread.</summary>
internal static class McpLyricReader
{
    /// <summary>
    ///     Every vocal track (index, name, colour, lines, syllables) and the syllables of one track in time order, paged: the
    ///     named one, or the first when none is named.
    /// </summary>
    public static object Lyrics(IMcpOpenChart chart, LyricsArgs args)
    {
        var project = McpChartScope.RequireProject(chart);
        var grid = new McpGrid(project.Beats);
        var revision = project.GetRevision();
        var tracks = project.VocalTracks.Select((t, i) => new
        {
            vocalTrack = i,
            vocalTrackName = t.Name,
            color = VocalTrackStyle.From(t).Hex,
            lines = t.Phrases.Count,
            syllables = t.Phrases.Sum(p => p.Lyrics.Count)
        }).ToList();
        var index = args.VocalTrack ?? 0;
        if (args.VocalTrack is not null &&
            (index < 0 || index >= project.VocalTracks.Count || !string.Equals(project.VocalTracks[index].Name, args.VocalTrackName, StringComparison.Ordinal)))
        {
            throw new McpToolException($"there is no vocal track {index} named \"{args.VocalTrackName}\"");
        }
        var rows = index < project.VocalTracks.Count ? Rows(grid, project.VocalTracks[index]) : [];
        var page = McpPaging.Take(rows, args.Cursor, McpPaging.MaxItems);
        return new
        {
            projectId = project.ProjectId,
            projectRevision = revision,
            tracks,
            shownTrack = index < project.VocalTracks.Count ? index : (int?)null,
            syllables = page.Items,
            total = page.Total,
            nextCursor = page.NextCursor
        };
    }

    private static List<object> Rows(McpGrid grid, VocalTrack track) =>
    [
        .. track.Phrases.SelectMany((phrase, line) => phrase.Lyrics.Select(l => (Line: line, Lyric: l)))
            .OrderBy(r => r.Lyric.Position)
            .Select(r => (object)new
            {
                line = r.Line,
                at = grid.Spell(r.Lyric.Position),
                ms = grid.Ms(r.Lyric.Position),
                end = grid.Spell(r.Lyric.EndPosition),
                endMs = grid.Ms(r.Lyric.EndPosition),
                text = r.Lyric.Text,
                wordPart = r.Lyric.IsWordPart,
                lineEnd = r.Lyric.IsPhraseEnd,
                note = r.Lyric.Note is >= 0 and <= 127 ? r.Lyric.Note : (int?)null,
                review = r.Lyric.ReviewReasons == LyricReviewReason.None ? null : r.Lyric.ReviewReasons.ToString()
            })
    ];
}
