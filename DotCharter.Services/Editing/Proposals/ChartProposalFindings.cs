using DotCharter.Services.Editing.Quality;

namespace DotCharter.Services.Editing.Proposals;

/// <summary>
///     The finding count both rule gates compare: the quality report's merged findings on a scratch copy, keyed by code,
///     arrangement, level and time. A proposal may not ADD a finding; one the chart already had is not its fault.
/// </summary>
internal static class ChartProposalFindings
{
    private static readonly string AudioCheckCode = ArrangementIssueType.NeedsAudioCheck.GetCode();
    private static readonly string HeldGripCode = ArrangementIssueType.HeldGripWithoutHandShape.GetCode();

    private static readonly string SlideInHintCode = ArrangementIssueType.LeftoverSlideIn.GetCode();

    private static readonly string BassOffChordCode = ArrangementIssueType.BassNoteOffGuitarChord.GetCode();
    private static readonly string OutsideKeyCode = ArrangementIssueType.NoteOutsideKey.GetCode();

    /// <summary>How many findings of each key <paramref name="project" /> has now.</summary>
    public static Dictionary<FindingKey, int> Count(ChartQualityReporter reporter, ChartProject project) =>
        Count(Read(reporter, project), null);

    /// <summary>
    ///     The findings <paramref name="project" /> has now, each keyed without its time and with its time in ms (null when
    ///     it has none), read before a step runs so they can be counted where the step moves them.
    /// </summary>
    public static List<(FindingKey Key, double? Ms, QualityFinding Finding)> Read(ChartQualityReporter reporter, ChartProject project)
    {
        var report = reporter.Build(project);
        var found = new List<(FindingKey, double?, QualityFinding)>();
        foreach (var f in report.Findings)
        {
            // D110 is the import's review reminder, one finding at the earliest unchecked audio spot: marking that spot
            // checked moves it to the next, which is progress and not a new finding.
            if (f.Code == AudioCheckCode) continue;
            // I50 is a hint the charter may ignore: a step that writes notes without a bar over them is not at fault.
            if (f.Code == HeldGripCode) continue;
            // I49 is a hint at a mark the charter set (a notes step may set one on purpose), not a fault a step adds.
            if (f.Code == SlideInHintCode) continue;
            // D132 and D133 are harmony hints read off the whole song: a step that writes notes in one part may move them in
            // another, and the charter decides what the music wants.
            if (f.Code == BassOffChordCode || f.Code == OutsideKeyCode) continue;
            var arrangement = f.Arrangement;
            var level = f.Level is null || f.Arrangement is null ? -1 : f.Arrangement.Levels.IndexOf(f.Level);
            found.Add((new FindingKey(f.Code, arrangement, level, long.MinValue), f.TimeMs, f));
        }

        return found;
    }

    /// <summary>
    ///     How many of <paramref name="found" /> there are per key, each at its time moved through <paramref name="mapMs" />
    ///     when given (where a step that moves the chart in time put it). Every finding the gate counts is placed on the
    ///     chart, so it moves with it; the audio-check reminder (D110), placed on the audio, is never counted.
    /// </summary>
    public static Dictionary<FindingKey, int> Count(List<(FindingKey Key, double? Ms, QualityFinding Finding)> found, Func<double, double>? mapMs)
    {
        var counts = new Dictionary<FindingKey, int>();
        foreach (var (key, ms, _) in found)
        {
            var at = ms is { } t ? (long)Math.Round(mapMs is null ? t : mapMs(t)) : long.MinValue;
            var placed = key with { Ms = at };
            counts[placed] = counts.GetValueOrDefault(placed) + 1;
        }

        return counts;
    }

    /// <summary>
    ///     The findings <paramref name="found" /> (read before the steps ran) that <paramref name="after" /> has fewer of,
    ///     moved through <paramref name="mapMs" /> the way the added ones are, so the same before/after counts give both
    ///     sides. Each is the finding as it stood, at its place on <paramref name="beats" /> (the chart before the steps),
    ///     with its text from <paramref name="text" />; a finding the charter ignored stays in the report, so it is never
    ///     listed unless it really went. Sorted by place, then code.
    /// </summary>
    public static List<ClearedFinding> Cleared(List<(FindingKey Key, double? Ms, QualityFinding Finding)> found,
        Dictionary<FindingKey, int> after, Func<double, double>? mapMs, IList<BeatMarker> beats, Func<QualityFinding, string> text)
    {
        var left = new Dictionary<FindingKey, int>(after);
        var rows = new List<(double Ms, ClearedFinding Row)>();
        foreach (var (key, ms, finding) in found)
        {
            var at = ms is { } t ? (long)Math.Round(mapMs is null ? t : mapMs(t)) : long.MinValue;
            var placed = key with { Ms = at };
            if (left.GetValueOrDefault(placed) > 0)
            {
                left[placed]--;
                continue;
            }

            rows.Add((ms ?? -1, new ClearedFinding(key.Code, ms is { } m ? TimelineMath.PositionFromMs(m, beats) : null, text(finding))));
        }

        return [.. rows.OrderBy(r => r.Ms).ThenBy(r => r.Row.Code, StringComparer.Ordinal).Select(r => r.Row)];
    }

    /// <summary>
    ///     One rejection per finding <paramref name="after" /> has more of than <paramref name="before" />, each at the
    ///     finding's own place on the chart (its time on <paramref name="beats" />), so a client is pointed at the note, hand
    ///     shape or phrase the finding is about. A finding with no time is placed by <paramref name="fallback" /> (null for
    ///     none). With <paramref name="existed" />, the findings of an arrangement not in it are left out: an arrangement the
    ///     proposal adds starts empty, as New arrangement makes it, and its "no notes yet" is not the proposal's fault.
    ///     Sorted by place, then code.
    /// </summary>
    public static List<ChartProposalRejection> Rejections(Dictionary<FindingKey, int> before, Dictionary<FindingKey, int> after,
        IList<BeatMarker> beats, IReadOnlySet<Arrangement>? existed = null, Func<FindingKey, FractionalPosition?>? fallback = null)
    {
        var rows = new List<(long Ms, ChartProposalRejection Row)>();
        foreach (var (key, count) in after)
        {
            var extra = count - before.GetValueOrDefault(key);
            if (extra <= 0 || (existed is not null && key.Arrangement is { } arrangement && !existed.Contains(arrangement))) continue;
            var at = key.Ms == long.MinValue ? fallback?.Invoke(key) : TimelineMath.PositionFromMs(key.Ms, beats);
            var where = key.Arrangement is { } a ? $" in {a.Name}" : "";
            var row = new ChartProposalRejection(ChartProposalRejectionCodes.Rules, $"it adds chart finding {key.Code}{where}", at)
            {
                Finding = key.Code
            };
            for (var i = 0; i < extra; i++) rows.Add((key.Ms, row));
        }

        return [.. rows.OrderBy(r => r.Ms).ThenBy(r => r.Row.Reason, StringComparer.Ordinal).Select(r => r.Row)];
    }

    /// <summary>
    ///     One finding's place: code, arrangement (the instance, not its index, so deleting an arrangement does not
    ///     move the findings of the ones after it onto new keys), level index, time in whole ms.
    /// </summary>
    internal readonly record struct FindingKey(string Code, Arrangement? Arrangement, int Level, long Ms);
}
