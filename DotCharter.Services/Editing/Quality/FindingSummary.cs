namespace DotCharter.Services.Editing.Quality;

/// <summary>
///     One finding as the summary counts it: its code, whether the charter ignored it, where it is (null when it has no
///     time) and the thing it stands for, which the caller gets back on a sample spot (to jump to it).
/// </summary>
public readonly record struct SummaryFinding(string Code, bool Ignored, string? At, double? Ms, FractionalPosition? Position, object? Source = null);

/// <summary>A sample spot: the finding's code, its place as the caller spelled it, its time and the thing it stands for.</summary>
public sealed record SummarySpot(string Code, string? At, double? Ms, object? Source);

/// <summary>How many findings one code has (<see cref="Count" /> without the ignored ones) and its first spot in time.</summary>
public sealed record CodeSummary(string Code, int Count, int Ignored, SummarySpot? First);

/// <summary>How many findings one song section holds, by code, with its first spot. <see cref="Iteration" /> counts a repeated name (chorus 2).</summary>
public sealed record SectionSummary(string Section, int Iteration, string? From, int Count, int Ignored, IReadOnlyDictionary<string, int> Codes, SummarySpot? First);

/// <summary>
///     Counts of findings per code and per song section, each with one sample spot, so a pattern (every I43 in the chorus)
///     shows without paging the list. One implementation for <c>get_findings</c> with <c>summary</c> over MCP and for the
///     Issues tab's summary, so the two always agree. A finding the charter ignored is counted apart (<see cref="Ignored" />),
///     not in <c>Count</c>. A section runs from its marker to the next; a finding before the first marker is listed under an
///     empty section name, and one with no time under <see cref="Untimed" />.
/// </summary>
public sealed record FindingSummary(int Total, int Ignored, int Untimed, IReadOnlyList<CodeSummary> ByCode, IReadOnlyList<SectionSummary> BySection)
{
    public static FindingSummary Build(IReadOnlyList<SummaryFinding> findings, IReadOnlyList<(FractionalPosition Position, string Name, string At)> sections)
    {
        var timed = findings.Where(f => f.Position is not null).OrderBy(f => f.Ms).ToList();
        var ordered = sections.OrderBy(s => s.Position).ToList();

        var byCode = findings
            .GroupBy(f => f.Code, StringComparer.Ordinal)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => new CodeSummary(
                g.Key,
                g.Count(f => !f.Ignored),
                g.Count(f => f.Ignored),
                Spot(g.Where(f => f.At is not null).OrderBy(f => f.Ms).Select(f => (SummaryFinding?)f).FirstOrDefault())))
            .ToList();

        var bySection = timed
            .GroupBy(f => SectionIndex(ordered, f.Position!.Value))
            .OrderBy(g => g.Key)
            .Select(g => new SectionSummary(
                g.Key < 0 ? "" : ordered[g.Key].Name,
                g.Key < 0 ? 0 : ordered.Take(g.Key + 1).Count(s => s.Name == ordered[g.Key].Name),
                g.Key < 0 ? null : ordered[g.Key].At,
                g.Count(f => !f.Ignored),
                g.Count(f => f.Ignored),
                g.GroupBy(f => f.Code, StringComparer.Ordinal).OrderBy(c => c.Key, StringComparer.Ordinal)
                    .ToDictionary(c => c.Key, c => c.Count(), StringComparer.Ordinal),
                Spot(g.First())))
            .ToList();

        return new FindingSummary(findings.Count(f => !f.Ignored), findings.Count(f => f.Ignored), findings.Count(f => f.Position is null), byCode, bySection);
    }

    // The last section marker at or before the position, or -1 before the first.
    private static int SectionIndex(List<(FractionalPosition Position, string Name, string At)> ordered, FractionalPosition position)
    {
        var index = -1;
        for (var i = 0; i < ordered.Count && ordered[i].Position <= position; i++) index = i;
        return index;
    }

    private static SummarySpot? Spot(SummaryFinding? finding) => finding is { } f ? new SummarySpot(f.Code, f.At, f.Ms, f.Source) : null;
}
