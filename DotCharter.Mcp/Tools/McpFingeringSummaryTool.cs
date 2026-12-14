using DotCharter.Services.Editing.Proposals;
using DotCharter.Tone.Diagnostics;

namespace DotCharter.Mcp.Tools;

/// <summary>
///     The <c>get_fingering_summary</c> read: for each phrase of a level the fret range, the widest stretch, the hand
///     shifts (how many, the biggest) and the busiest one or two measures (<see cref="ChartFingeringSummary" />), the
///     hardest phrase first. Nothing is proposed or held.
/// </summary>
internal static class McpFingeringSummaryTool
{
    /// <summary>The phrases listed when <c>limit</c> is left out.</summary>
    public const int DefaultLimit = 20;

    /// <summary>The most phrases one call lists.</summary>
    public const int MaxLimit = 100;

    public static async Task<object> ReadAsync(IUiDispatcher ui, IMcpOpenChart chart, FingeringSummaryArgs args)
    {
        var limit = args.Limit ?? DefaultLimit;
        if (limit is < 1 or > MaxLimit) throw new McpToolException($"limit is 1 to {MaxLimit}");
        var read = await ui.InvokeAsync(() =>
        {
            var scope = McpChartScope.Open(chart, args.Arrangement, args.ArrangementName, args.Level);
            if (scope.Arrangement.Levels.Count == 0) throw new McpToolException($"arrangement {args.Arrangement} has no level to read");
            return (scope, Arrangement: ChartProjectCloner.CloneArrangement(scope.Arrangement, retainIdentities: true), Beats: scope.Project.Beats.ToList());
        });
        return await Task.Run(() =>
        {
            var rows = ChartFingeringSummary.Read(read.Arrangement, read.scope.LevelIndex, read.Beats, args.Bass)
                .Select((p, i) => (Phrase: p, Order: i)).OrderByDescending(r => r.Phrase.Score).ThenBy(r => r.Order).ToList();
            var grid = read.scope.Grid;
            return new Dictionary<string, object?>
            {
                ["projectId"] = read.scope.Project.ProjectId,
                ["arrangement"] = read.scope.ArrangementIndex,
                ["level"] = read.scope.LevelIndex,
                ["revision"] = read.scope.Revision,
                ["mode"] = (args.Bass ?? ArrangementInstrument.IsBassPart(read.Arrangement)) ? "bass" : "guitar",
                ["phrases"] = rows.Count,
                ["hardestFirst"] = rows.Take(limit).Select(r => Row(grid, r.Phrase)).ToList()
            };
        });
    }

    private static object Row(McpGrid grid, PhraseFingering p) => new
    {
        phrase = p.Name,
        from = grid.Spell(p.Start),
        to = p.End is { } end ? grid.Spell(end) : null,
        fretRange = new { low = p.LowFret, high = p.HighFret },
        widestStretch = p.WidestStretch,
        widestStretchAt = p.WidestStretchAt is { } at ? grid.Spell(at) : null,
        overStretch = p.OverStretch,
        shifts = p.Shifts,
        biggestShift = p.BiggestShift,
        biggestShiftAt = p.BiggestShiftAt is { } shiftAt ? grid.Spell(shiftAt) : null,
        score = Math.Round(p.Score, 2),
        busiest = p.Busiest.Select(s => new { at = grid.Spell(s.At), shifts = s.Shifts, fretsMoved = s.FretsMoved, stretch = s.Stretch })
    };
}

/// <summary>
///     get_fingering_summary: phrases of <c>level</c> (the shown one when left out), the hardest first, at most <c>limit</c>
///     (20 when left out). <c>bass</c> picks the bass hand (true) or the guitar hand (false); left out, a bass arrangement gets the bass hand.
/// </summary>
internal sealed record FingeringSummaryArgs(int Arrangement, string ArrangementName, int? Level = null, bool? Bass = null, int? Limit = null);
