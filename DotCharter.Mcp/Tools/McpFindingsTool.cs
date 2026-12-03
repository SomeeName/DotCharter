using DotCharter.Localization;
using DotCharter.Services.Editing.Quality;
using DotCharter.Tone.Diagnostics;

namespace DotCharter.Mcp.Tools;

/// <summary>
///     <c>get_findings</c>: the quality report's merged findings for one arrangement. The chart is
///     copied on the UI thread and the report is built on the copy off it, as the inspector's
///     report does; messages are in English.
/// </summary>
internal sealed class McpFindingsTool(ChartQualityReporter reporter, IUiDispatcher ui, IMcpOpenChart chart)
{
    private readonly ILocalizationService _english = new McpEnglishText();

    public async Task<object> ReadAsync(FindingArgs args)
    {
        var (scope, copy, range) = await ui.InvokeAsync(() =>
        {
            var scope = McpChartScope.Open(chart, args.Arrangement, args.ArrangementName, null);
            var range = scope.Range(args.FromMeasure, args.ToMeasure, args.FromMs, args.ToMs);
            return (scope, ChartProjectCloner.Clone(scope.Project), range);
        });

        var arrangement = copy.Arrangements[scope.ArrangementIndex];
        var codes = args.Codes is null ? null : new HashSet<string>(args.Codes, StringComparer.OrdinalIgnoreCase);
        var rows = reporter.Build(copy).Findings
            .Where(f => ReferenceEquals(f.Arrangement, arrangement))
            .Where(f => codes is null || codes.Contains(f.Code))
            .Where(f => f.TimeMs is not { } ms || range.Contains(Math.Round(ms, 1)))
            .OrderBy(f => f.TimeMs ?? -1)
            .Select(f => (object)new
            {
                code = f.Code,
                severity = f.Severity.ToString().ToLowerInvariant(),
                message = QualityFindingText.Message(f, _english),
                ms = f.TimeMs is { } ms ? Math.Round(ms, 1) : (double?)null,
                measure = f.TimeMs is { } t ? scope.Grid.MeasureAtMs(t) : (int?)null,
                level = f.Level is { } level ? arrangement.Levels.IndexOf(level) : (int?)null,
                autoFix = f.Fix != Services.Export.Validation.ExportFixKind.None
            })
            .ToList();
        return McpChartReader.Paged(scope, "findings", McpPaging.Take(rows, args.Cursor, scope.Revision, McpPaging.MaxFindings));
    }
}
