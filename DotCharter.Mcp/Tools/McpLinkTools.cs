using DotCharter.Core.Linking;
using DotCharter.Services.Editing.Linking;
using DotCharter.Tone.Diagnostics;

namespace DotCharter.Mcp.Tools;

/// <summary>
///     The link read tools: the project's link groups, and the editor's link suggestions across arrangements
///     (<see cref="LinkSuggestionFinder" />, the finder behind Link all). Runs are spelled as the link steps of
///     <c>propose_steps</c> take them: arrangement index and name, first and last measure (1-based, inclusive).
/// </summary>
internal sealed class McpLinkTools(IUiDispatcher ui, IMcpOpenChart chart, Func<MeasureContentOptions> linkRule)
{
    /// <summary>The most groups or suggestions one page holds.</summary>
    public const int MaxRows = 200;

    /// <summary>Every link group: id, letter, name and placements, on the UI thread.</summary>
    public object Groups(LinkGroupsArgs args)
    {
        var project = McpChartScope.RequireProject(chart);
        var grid = new McpGrid(project.Beats);
        var rows = project.LinkGroups.Select(g => new
        {
            groupId = g.Id,
            group = g.Letter,
            name = g.Name,
            placements = g.Placements.Where(p => p.Arrangement is not null)
                .Select(p => Run(project, grid, p.Arrangement!, p.Position, p.EndPosition)).ToList()
        }).ToList();
        var page = McpPaging.Take(rows, args.Cursor, MaxRows);
        return new
        {
            projectId = project.ProjectId,
            projectRevision = project.GetRevision(),
            total = page.Total,
            groups = page.Items,
            nextCursor = page.NextCursor
        };
    }

    /// <summary>
    ///     What could be linked in the picked arrangements: copied on the UI thread, searched off it under the
    ///     finder's own work limit. A near match (<c>nearMatch</c>) says where it first differs and is never linked
    ///     by <c>linkAll</c>; a suggestion with <c>join</c> adds its runs to that existing group.
    /// </summary>
    public async Task<object> SuggestionsAsync(LinkSuggestionsArgs args)
    {
        var (set, rule) = await ui.InvokeAsync(() =>
        {
            var live = McpArrangementSet.Open(chart, args.Arrangements, 1);
            return (live.On(ChartProjectCloner.Clone(live.Project, retainIdentities: true)), linkRule());
        });
        var project = set.Project;
        var grid = new McpGrid(project.Beats);
        var measures = MeasureGrid.Build(project.Beats);
        var suggestions = LinkSuggestionFinder.Find(project, [.. set.Picked.Select(p => p.Arrangement)], null, rule);
        var rows = suggestions.Select(s => new
        {
            name = s.Name,
            measures = s.MeasureCount,
            runs = s.Runs.Select(r => Run(project, grid, r.Arrangement, r.Start, r.End)).ToList(),
            fromRepeats = s.FromRepeats,
            join = s.Join is { } join ? new { groupId = join.GroupId, group = join.Letter } : null,
            nearMatch = s.RequiresReview,
            mismatch = s.Mismatch is { } m ? Mismatch(grid, measures, m) : null
        }).ToList();
        return set.Page("suggestions", rows, args.Cursor, MaxRows, new()
        {
            ["linkable"] = suggestions.Count(s => !s.RequiresReview),
            ["nearMatches"] = suggestions.Count(s => s.RequiresReview)
        });
    }

    /// <summary>
    ///     Bars that play a riff except for one or two notes (<see cref="NearRepeatFinder" />), per picked
    ///     arrangement, on its hardest level: copied on the UI thread, matched off it. Each group names the bars that play
    ///     the riff exactly and every odd bar with the notes where it differs (string/fret, "-" for none).
    /// </summary>
    public async Task<object> NearRepeatsAsync(LinkSuggestionsArgs args)
    {
        var set = await ui.InvokeAsync(() =>
        {
            var live = McpArrangementSet.Open(chart, args.Arrangements, 1);
            return live.On(ChartProjectCloner.Clone(live.Project, retainIdentities: true));
        });
        var project = set.Project;
        var grid = new McpGrid(project.Beats);
        var rows = new List<object>();
        foreach (var pick in set.Picked)
        {
            if (pick.Arrangement.Levels.MaxBy(l => l.DifficultyIndex) is not { } level) continue;
            var index = new MeasureContentIndex(pick.Arrangement, level, project.Beats, MeasureContentOptions.SoundsOnly);
            rows.AddRange(NearRepeatFinder.Find(index).Select(g => (object)new
            {
                arrangement = pick.Index,
                arrangementName = pick.Arrangement.Name,
                riff = g.ReferenceMeasures.Select(m => grid.MeasureOf(index.Measures[m].Start)).ToList(),
                copies = g.ReferenceMeasures.Count,
                nearRepeats = g.Variants.Select(v => new
                {
                    measure = grid.MeasureOf(index.Measures[v.Measure].Start),
                    differences = v.Differences.Select(d => new
                    {
                        at = grid.Spell(index.Measures[v.Measure].Start + d.Beat),
                        plays = NearRepeatFinder.Describe(d.Other),
                        riffPlays = NearRepeatFinder.Describe(d.Reference)
                    }).ToList()
                }).ToList()
            }));
        }

        return set.Page("groups", rows, args.Cursor, MaxRows, []);
    }

    private static object Run(ChartProject project, McpGrid grid, Arrangement arrangement, FractionalPosition start, FractionalPosition end) => new
    {
        arrangement = project.Arrangements.IndexOf(arrangement),
        arrangementName = arrangement.Name,
        fromMeasure = grid.MeasureOf(start),
        toMeasure = grid.MeasureOf(new FractionalPosition(Math.Max(start.BeatId, end.BeatId - 1)))
    };

    private static object Mismatch(McpGrid grid, IReadOnlyList<MeasureSpan> measures, LinkMismatch m) => new
    {
        kind = McpArrangementSet.Camel(m.Kind),
        measure = m.Measure >= 0 && m.Measure < measures.Count ? grid.MeasureOf(measures[m.Measure].Start) : (int?)null,
        refusal = m.Refusal == LinkCreateRefusal.None ? null : McpArrangementSet.Camel(m.Refusal),
        difference = m.Difference is { } d ? McpArrangementSet.Camel(d.Kind) : null,
        values = m.Difference is { } v ? new[] { v.Reference, v.Other } : null
    };
}
