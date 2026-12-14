using DotCharter.Core.Domain.Validation;
using DotCharter.Localization;
using DotCharter.Services.Editing.ChordShapes;
using DotCharter.Services.Editing.Quality;
using DotCharter.Services.Editing.Validation;
using DotCharter.Tone.Diagnostics;

namespace DotCharter.Mcp.Tools;

/// <summary>
///     <c>get_findings</c>: the quality report's merged findings for one arrangement. The chart is
///     copied on the UI thread and the report is built on the copy off it, as the inspector's
///     report does, with the song audio's length as the Issues tab passes it (a scratch has the live chart's); messages are in English. A warning the charter ignored on the Issues tab is listed with
///     <c>ignored</c> true (the ignoreFinding and unignoreFinding steps change that). Each timed finding has its
///     place as <c>at</c> (measure.beat) beside <c>ms</c>; the finding steps take either.
/// </summary>
internal sealed class McpFindingsTool(ChartQualityReporter reporter, IUiDispatcher ui, IMcpOpenChart chart, IChordNamingPolicy naming)
{
    private readonly ILocalizationService _english = new McpEnglishText();

    public async Task<object> ReadAsync(FindingArgs args)
    {
        var (scope, copy, range, audioLengthMs) = await ui.InvokeAsync(() =>
        {
            var scope = McpChartScope.Open(chart, args.Arrangement, args.ArrangementName, null);
            var range = scope.Range(args.FromMeasure, args.ToMeasure, args.FromMs, args.ToMs);
            return (scope, ChartProjectCloner.Clone(scope.Project), range, chart.AudioLengthMs);
        });

        var arrangement = copy.Arrangements[scope.ArrangementIndex];
        var ignoredSet = copy.IgnoredFindings.ToHashSet();
        var reasons = copy.IgnoredFindings.Where(e => e.Reason.Length > 0).ToDictionary(e => e, e => e.Reason);
        var codes = args.Codes is null ? null : new HashSet<string>(args.Codes, StringComparer.OrdinalIgnoreCase);
        var kept = reporter.Build(copy, audioLengthMs).Findings
            .Where(f => ReferenceEquals(f.Arrangement, arrangement))
            .Where(f => codes is null || codes.Contains(f.Code))
            .Where(f => f.TimeMs is not { } ms || range.Contains(Math.Round(ms, 1)))
            .OrderBy(f => f.TimeMs ?? -1)
            .ToList();
        if (args.Summary == true) return Summary(scope, kept, arrangement, copy, ignoredSet);
        var rows = kept
            .Select(f => (object)new
            {
                code = f.Code,
                severity = f.Severity.ToString().ToLowerInvariant(),
                message = QualityFindingText.Message(f, _english),
                at = f.TimeMs is { } spelled ? scope.Grid.SpellMs(spelled) : null,
                ms = f.TimeMs is { } ms ? Math.Round(ms, 1) : (double?)null,
                measure = f.TimeMs is { } t ? scope.Grid.MeasureAtMs(t) : (int?)null,
                level = f.Level is { } level ? arrangement.Levels.IndexOf(level) : (int?)null,
                autoFix = f.Fix != Services.Export.Validation.ExportFixKind.None,
                ignored = f.Rule is { } rule && FindingIgnores.IsIgnorable(rule) && ignoredSet.Contains(FindingIgnores.EntryFor(rule, copy)),
                reason = f.Rule is { } r2 && FindingIgnores.IsIgnorable(r2) && reasons.TryGetValue(FindingIgnores.EntryFor(r2, copy), out var why) ? why : null,
                fixes = Fixes(f, copy, arrangement)
            })
            .ToList();
        return McpChartReader.Paged(scope, "findings", rows, args.Cursor, McpPaging.MaxFindings);
    }

    // Counts per code and per song section with a sample spot each, in place of the list.
    private static object Summary(McpChartScope scope, List<QualityFinding> found, Arrangement arrangement, ChartProject copy, HashSet<IgnoredFinding> ignoredSet)
    {
        var findings = found.Select(f => new SummaryFinding(
            f.Code,
            f.Rule is { } rule && FindingIgnores.IsIgnorable(rule) && ignoredSet.Contains(FindingIgnores.EntryFor(rule, copy)),
            f.TimeMs is { } ms ? scope.Grid.SpellMs(ms) : null,
            f.TimeMs is { } t ? Math.Round(t, 1) : null,
            scope.Grid.PositionAtMs(f.TimeMs))).ToList();
        var sections = arrangement.EventPoints.Where(e => e.Section.Length > 0)
            .Select(e => (e.Position, e.Section, scope.Grid.Spell(e.Position))).ToList();
        var result = new Dictionary<string, object?>
        {
            ["projectId"] = scope.Project.ProjectId,
            ["arrangement"] = scope.ArrangementIndex,
            ["revision"] = scope.Revision,
            ["summary"] = McpFindingSummary.Build(findings, sections)
        };
        return result;
    }

    // The fix on offer, planned on the copy the report was built on (the level the finding belongs to, else the hardest).
    private object Fixes(QualityFinding finding, ChartProject copy, Arrangement arrangement)
    {
        var level = finding.Level ?? ChartLevels.Hardest(arrangement);
        if (finding.Rule is not { } rule || IssueFixPreview.Of(naming, rule, arrangement, level, copy.Beats, copy) is not { } preview)
            return new { available = false };
        return new
        {
            available = true,
            fix = Text(preview.Fix),
            preview = Text(preview.FixTip),
            alternative = preview.Alternative is { } alt ? Text(alt) : null,
            alternativePreview = preview.AlternativeTip is { } altTip ? Text(altTip) : null
        };
    }

    private string Text(IssueTextRef text) => text.Args is { Count: > 0 } args
        ? _english.Format(text.Key, [.. args.Select(a => a is IssueTextRef inner ? Text(inner) : a)])
        : _english[text.Key];
}
