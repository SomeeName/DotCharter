using DotCharter.Services.Editing.Proposals;

namespace DotCharter.Mcp;

/// <summary>One stretch of measures a proposal touches, drawn as the chart is now and as it would be after the proposal.</summary>
public sealed record ProposalPicture(ChartTouchedRegion Region, McpPng Before, McpPng After);

/// <summary>The before and after pictures of a held proposal, and how many measures it touches in all (the pictures cover at most a few stretches of them).</summary>
public sealed record ProposalPictureSet(string ProposalId, int TouchedMeasures, IReadOnlyList<ProposalPicture> Pictures);

/// <summary>
///     Draws the measures a held chart proposal touches, before and after, with the app's own 2D timeline
///     (<see cref="IMcpChartImages" />, the picture source of <c>render_measures</c>): the proposal is run on a copy of the project
///     (<see cref="ChartProposalHost.BuildAfter" />), <see cref="ChartTouchedMeasures" /> names the measures that differ, and each
///     stretch is drawn from both copies at the same size. Lazy: nothing is drawn until a caller asks, and the answer is kept per
///     proposal and project revision, so asking again costs nothing. UI thread only.
/// </summary>
public sealed class ProposalPictures(ChartProposalHost host, IMcpChartImages? images)
{
    /// <summary>How wide one measure is drawn, in pixels; smaller than <c>render_measures</c>, as these are a glance.</summary>
    public const int PixelsPerMeasure = 240;

    /// <summary>How tall each picture is, in pixels.</summary>
    public const int Height = 260;

    private const int MaxCached = 12;

    private readonly Dictionary<(string Id, long Revision), ProposalPictureSet?> _cache = [];
    private readonly Queue<(string Id, long Revision)> _order = new();

    /// <summary>True when this build can draw pictures at all.</summary>
    public bool Available => images is not null;

    /// <summary>How many sets were drawn rather than answered from the cache.</summary>
    public int Drawn { get; private set; }

    /// <summary>Gets the drawing ready off the UI thread (the graphics device); see <see cref="IMcpChartImages.PrepareAsync" />.</summary>
    public Task PrepareAsync() => images?.PrepareAsync() ?? Task.CompletedTask;

    /// <summary>
    ///     The pictures of held chart proposal <paramref name="id" /> on <paramref name="project" />; null when it is not a held chart
    ///     proposal, cannot run any more, or changes no measure. A picture that cannot be drawn throws
    ///     <see cref="InvalidOperationException" /> with the reason.
    /// </summary>
    public ProposalPictureSet? Of(ChartProject project, string id)
    {
        ArgumentNullException.ThrowIfNull(project);
        if (images is null) throw new InvalidOperationException("chart pictures are not available in this build");
        var key = (id, project.GetRevision());
        if (_cache.TryGetValue(key, out var kept)) return kept;
        var set = Draw(project, id);
        _cache[key] = set;
        _order.Enqueue(key);
        while (_order.Count > MaxCached) _cache.Remove(_order.Dequeue());
        Drawn++;
        return set;
    }

    private ProposalPictureSet? Draw(ChartProject project, string id)
    {
        if (host.BuildAfter(project, id) is not { } pair) return null;
        var level = host.List(null).FirstOrDefault(p => p.Id == id)?.LevelIndex ?? 0;
        var regions = ChartTouchedMeasures.Of(pair.Before, pair.After, level, out var touched);
        if (regions.Count == 0) return null;
        var gridBefore = new McpGrid(pair.Before.Beats);
        var gridAfter = new McpGrid(pair.After.Beats);
        var pictures = new List<ProposalPicture>();
        foreach (var region in regions)
        {
            var before = Picture(pair.Before, gridBefore, region);
            var after = Picture(pair.After, gridAfter, region);
            if (before is not null && after is not null) pictures.Add(new ProposalPicture(region, before, after));
        }

        return pictures.Count == 0 ? null : new ProposalPictureSet(id, touched, pictures);
    }

    private McpPng? Picture(ChartProject copy, McpGrid grid, ChartTouchedRegion region)
    {
        if (grid.MeasureCount == 0 || region.ArrangementIndex >= copy.Arrangements.Count) return null;
        var arrangement = copy.Arrangements[region.ArrangementIndex];
        if (arrangement.Levels.Count == 0) return null;
        var first = Math.Clamp(region.FirstMeasure, 1, grid.MeasureCount);
        var last = Math.Clamp(region.LastMeasure, first, grid.MeasureCount);
        var fromMs = grid.Ms(new FractionalPosition(grid.MeasureStartBeat(first)));
        var toMs = grid.Ms(new FractionalPosition(grid.MeasureEndBeat(last)));
        if (toMs <= fromMs) return null;
        var level = arrangement.Levels[Math.Min(region.LevelIndex, arrangement.Levels.Count - 1)];
        // The width follows the stretch the region names, so the two pictures of a pair are the same size.
        return images!.Timeline(arrangement, level, fromMs, toMs, (region.LastMeasure - region.FirstMeasure + 1) * PixelsPerMeasure, Height, copy);
    }
}
