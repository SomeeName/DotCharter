namespace DotCharter.Services.Editing.Validation;

/// <summary>
///     The chart-check rules DLC Builder runs too, each with the words DLC Builder reports it under. Ignoring one of
///     these in DotCharter only hides it here: DLC Builder still reports it when the package is built, so export
///     readiness warns about every ignored finding whose code is in this list. The ONE list; add a rule here when DLC
///     Builder is found to check it. Pure: <c>DlcBuilderAlsoChecksTests</c>.
/// </summary>
public static class DlcBuilderAlsoChecks
{
    /// <summary>Rule code to DLC Builder's own words for it.</summary>
    public static readonly IReadOnlyDictionary<string, string> Rules = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["I43"] = "Finger used changes during slide"
    };

    /// <summary>Whether DLC Builder reports findings of <paramref name="code" /> as well.</summary>
    public static bool Covers(string code) => Rules.ContainsKey(code);

    /// <summary>
    ///     The ignored findings DLC Builder still reports, counted per code in the order the codes first appear:
    ///     what export readiness warns about.
    /// </summary>
    public static IReadOnlyList<(string Code, int Count)> Among(IEnumerable<ArrangementIssue> ignored) =>
        [.. ignored.Where(i => Covers(i.Code)).GroupBy(i => i.Code, StringComparer.OrdinalIgnoreCase).Select(g => (g.Key, g.Count()))];
}
