using DotCharter.Services.Editing.Quality;

namespace DotCharter.Mcp.Tools;

/// <summary>
///     <c>get_findings</c> with <c>summary</c>: the counts <see cref="FindingSummary" /> builds (the Issues tab's summary
///     reads the same), shaped as the tool's JSON: per code, and per song section with one sample spot each.
/// </summary>
internal static class McpFindingSummary
{
    public static object Build(IReadOnlyList<SummaryFinding> findings, IReadOnlyList<(FractionalPosition Position, string Name, string At)> sections)
    {
        var summary = FindingSummary.Build(findings, sections);
        return new
        {
            total = summary.Total,
            ignored = summary.Ignored,
            untimed = summary.Untimed,
            byCode = summary.ByCode.Select(c => new { code = c.Code, count = c.Count, ignored = c.Ignored, first = Spot(c.First) }).ToList(),
            bySection = summary.BySection.Select(s => new
            {
                section = s.Section,
                iteration = s.Iteration,
                from = s.From,
                count = s.Count,
                ignored = s.Ignored,
                codes = s.Codes,
                first = Spot(s.First)
            }).ToList()
        };
    }

    private static object? Spot(SummarySpot? spot) =>
        spot is null ? null : new { code = spot.Code, at = spot.At, ms = spot.Ms is { } ms ? Math.Round(ms, 1) : (double?)null };
}
