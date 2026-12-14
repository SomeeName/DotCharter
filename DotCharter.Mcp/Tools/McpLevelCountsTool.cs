using DotCharter.Services.Editing.Proposals;
using DotCharter.Tone.Diagnostics;

namespace DotCharter.Mcp.Tools;

/// <summary>
///     The <c>get_level_counts</c> read: per phrase, the notes and chords of every difficulty level with what each level adds,
///     and uneven steps marked (<see cref="ChartLevelNoteCounts" />). Nothing is proposed or held.
/// </summary>
internal static class McpLevelCountsTool
{
    public static async Task<object> ReadAsync(IUiDispatcher ui, IMcpOpenChart chart, LevelCountsArgs args)
    {
        var read = await ui.InvokeAsync(() =>
        {
            var scope = McpChartScope.Open(chart, args.Arrangement, args.ArrangementName, null);
            if (scope.Arrangement.Levels.Count == 0) throw new McpToolException($"arrangement {args.Arrangement} has no level to read");
            return (scope, Arrangement: ChartProjectCloner.CloneArrangement(scope.Arrangement, retainIdentities: true));
        });
        return await Task.Run(() =>
        {
            var rows = ChartLevelNoteCounts.Read(read.Arrangement);
            var grid = read.scope.Grid;
            var shown = args.UnevenOnly == true ? rows.Where(r => r.HasUnevenJump).ToList() : rows.ToList();
            return new Dictionary<string, object?>
            {
                ["projectId"] = read.scope.Project.ProjectId,
                ["arrangement"] = read.scope.ArrangementIndex,
                ["revision"] = read.scope.Revision,
                ["levels"] = read.Arrangement.Levels.Count,
                ["phrases"] = rows.Count,
                ["uneven"] = rows.Count(r => r.HasUnevenJump),
                ["table"] = shown.Select(p => Row(grid, p)).ToList()
            };
        });
    }

    private static object Row(McpGrid grid, PhraseLevelCounts p) => new
    {
        phrase = p.Name,
        from = grid.Spell(p.Start),
        to = p.End is { } end ? grid.Spell(end) : null,
        levels = p.Levels.Select(l => new
        {
            level = l.Level,
            notes = l.Notes,
            chords = l.Chords,
            added = l.Added,
            jump = l.Jump == LevelJumpKind.None ? null : l.Jump == LevelJumpKind.BigJump ? "bigJump" : "addsNothing"
        })
    };
}

/// <summary>get_level_counts: every phrase's notes and chords per level, with uneven steps marked; <c>unevenOnly</c> lists only phrases with a marked step.</summary>
internal sealed record LevelCountsArgs(int Arrangement, string ArrangementName, bool? UnevenOnly = null);
