using DotCharter.Services.Editing.Proposals;
using DotCharter.Tone.Diagnostics;

namespace DotCharter.Mcp.Tools;

/// <summary>
///     The <c>suggest_anchors</c> read, the dry run of the <c>suggestAnchors</c> step: the anchors of measures
///     <c>fromMeasure</c> to <c>toMeasure</c> as they are, next to the smallest set the charting rules allow
///     (<see cref="AnchorSuggester" />), with the guarded findings of the range before and after. Nothing is proposed or held.
/// </summary>
internal static class McpAnchorSuggestTool
{
    public static async Task<object> SuggestAsync(IUiDispatcher ui, IMcpOpenChart chart, SuggestAnchorsArgs args)
    {
        var read = await ui.InvokeAsync(() =>
        {
            var scope = McpChartScope.Open(chart, args.Arrangement, args.ArrangementName, args.Level);
            if (scope.Arrangement.Levels.Count == 0) throw new McpToolException($"arrangement {args.Arrangement} has no level to read");
            var (first, last) = scope.Measures(args.FromMeasure, args.ToMeasure);
            var start = new FractionalPosition(scope.Grid.MeasureStartBeat(first));
            var end = new FractionalPosition(scope.Grid.MeasureEndBeat(last));
            return (scope, Arrangement: ChartProjectCloner.CloneArrangement(scope.Arrangement, retainIdentities: true), Beats: scope.Project.Beats.ToList(),
                start, end);
        });
        return await Task.Run(() =>
        {
            var suggestion = AnchorSuggester.Suggest(read.Arrangement, read.scope.LevelIndex, read.Beats, read.start, read.end);
            var grid = read.scope.Grid;
            object Anchors(IEnumerable<FretAnchor> anchors) => anchors.Select(a => new { at = grid.Spell(a.Position), fret = a.Fret, width = a.Width }).ToList();
            return new Dictionary<string, object?>
            {
                ["projectId"] = read.scope.Project.ProjectId,
                ["arrangement"] = read.scope.ArrangementIndex,
                ["level"] = read.scope.LevelIndex,
                ["revision"] = read.scope.Revision,
                ["status"] = suggestion.Action is null ? "none" : "suggested",
                ["code"] = suggestion.Code,
                ["reason"] = suggestion.Reason,
                ["current"] = Anchors(suggestion.Current),
                ["suggested"] = Anchors(suggestion.Suggested),
                ["findings"] = new { current = suggestion.CurrentFindings, suggested = suggestion.SuggestedFindings },
                ["step"] = suggestion.Action is null ? null : Step(args)
            };
        });
    }

    // The step that makes the suggestion, as propose_steps takes it.
    private static object Step(SuggestAnchorsArgs a) =>
        new { op = "suggestAnchors", arrangement = a.Arrangement, arrangementName = a.ArrangementName, level = a.Level, fromMeasure = a.FromMeasure, toMeasure = a.ToMeasure };
}

/// <summary>suggest_anchors: measures <c>fromMeasure</c> to <c>toMeasure</c> (1-based, inclusive; a phrase's measures) of <c>level</c> (the shown one when left out).</summary>
internal sealed record SuggestAnchorsArgs(int Arrangement, string ArrangementName, int FromMeasure, int ToMeasure, int? Level = null);
