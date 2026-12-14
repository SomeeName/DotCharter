namespace DotCharter.Analysis.Features;

/// <summary>One bar to check: its measure number, the index of the section it is in, and where it starts and ends.</summary>
public readonly record struct StemRhythmBar(int Measure, int Section, double StartMs, double EndMs);

/// <summary>Another bar whose drums fit a bar's (or a section's) attacks better, and how well.</summary>
public sealed record StemRhythmMatch(int Measure, int Section, double Agreement);

/// <summary>One bar's agreement (null with nothing on either side), its counts, and a bar elsewhere that fits better.</summary>
public sealed record StemRhythmBarResult(int Measure, int Section, double? Agreement, int Attacks, int Kicks, int Snares, StemRhythmMatch? Better);

/// <summary>
///     One section: its bars' pooled agreement, the bars that disagree most, and another section whose drums fit its
///     attacks better (laid bar by bar from each section's first bar), when one does.
/// </summary>
public sealed record StemRhythmSectionResult(int Section, int FirstMeasure, int LastMeasure, double? Agreement, IReadOnlyList<StemRhythmBarResult> WorstBars,
    StemRhythmMatch? Better);

/// <summary>
///     Compares a chart's attack pattern with a drum stem's kick and snare hits, bar by bar. The agreement of a bar is
///     the share of attacks and hits that find a partner on the other side within the tolerance (1 when every attack
///     lands on a hit and every hit has an attack, 0 when none do). A rhythm copied from the wrong place shows as a bar
///     whose attacks fit another bar's drums, in its place in that bar, clearly better than its own. Pure and deterministic.
/// </summary>
public static class StemRhythmCheck
{
    /// <summary>How much better another bar or section must fit before it is named.</summary>
    public const double BetterMargin = 0.25;

    /// <summary>A bar under this agreement is listed with its section's worst bars.</summary>
    public const double WorstBelow = 0.8;

    /// <summary>The most bars listed per section.</summary>
    public const int MaxWorstBars = 3;

    /// <summary>
    ///     Checks <paramref name="bars" /> (in time order); <paramref name="attacks" /> are the chart's attack times and
    ///     <paramref name="hits" /> the drum hits, both in ms and in time order.
    /// </summary>
    public static IReadOnlyList<StemRhythmSectionResult> Check(IReadOnlyList<StemRhythmBar> bars, IReadOnlyList<double> attacks, IReadOnlyList<DrumHit> hits,
        double toleranceMs)
    {
        // Each bar is read from one tolerance before its start, so a hit a little early still counts in its own bar.
        var times = hits.Select(h => h.TimeMs).ToList();
        var patterns = bars.Select(bar =>
        {
            var w = bar with { StartMs = bar.StartMs - toleranceMs, EndMs = bar.EndMs - toleranceMs };
            return new Pattern(bar, Relative(attacks, w), Relative(times, w), hits.Count(h => Inside(h.TimeMs, w) && h.Kind == DrumHitKind.Kick),
                hits.Count(h => Inside(h.TimeMs, w) && h.Kind == DrumHitKind.Snare));
        }).ToList();
        var results = patterns.Select(p => Bar(p, patterns, toleranceMs)).ToList();
        return
        [
            .. bars.Select(b => b.Section).Distinct().Select(section =>
            {
                var own = Enumerable.Range(0, bars.Count).Where(i => bars[i].Section == section).ToList();
                return Section(section, own, patterns, results, toleranceMs);
            })
        ];
    }

    private static StemRhythmBarResult Bar(Pattern bar, List<Pattern> all, double toleranceMs)
    {
        var tolerance = toleranceMs / bar.LengthMs;
        var (matched, total) = Agree(bar.Attacks, bar.Hits, tolerance);
        double? agreement = total == 0 ? null : (double)matched / total;
        StemRhythmMatch? better = null;
        if (agreement is { } a && bar.Attacks.Count > 0)
        {
            foreach (var other in all)
            {
                if (other.Bar.Section == bar.Bar.Section || other.Hits.Count == 0) continue;
                var (m, t) = Agree(bar.Attacks, other.Hits, tolerance);
                var fit = (double)m / t;
                if (fit >= a + BetterMargin && fit > (better?.Agreement ?? 0)) better = new StemRhythmMatch(other.Bar.Measure, other.Bar.Section, fit);
            }
        }

        return new StemRhythmBarResult(bar.Bar.Measure, bar.Bar.Section, agreement, bar.Attacks.Count, bar.Kicks, bar.Snares, better);
    }

    private static StemRhythmSectionResult Section(int section, List<int> own, List<Pattern> patterns, List<StemRhythmBarResult> results, double toleranceMs)
    {
        int matched = 0, total = 0;
        foreach (var i in own)
        {
            var (m, t) = Agree(patterns[i].Attacks, patterns[i].Hits, toleranceMs / patterns[i].LengthMs);
            matched += m;
            total += t;
        }

        var worst = own.Select(i => results[i]).Where(r => r.Agreement < WorstBelow).OrderBy(r => r.Agreement).ThenBy(r => r.Measure).Take(MaxWorstBars).ToList();
        var ownFit = Laid(own, own, patterns, toleranceMs);
        StemRhythmMatch? better = null;
        foreach (var other in patterns.Select(p => p.Bar.Section).Distinct().Where(s => s != section))
        {
            var theirs = Enumerable.Range(0, patterns.Count).Where(i => patterns[i].Bar.Section == other).ToList();
            if (Laid(own, theirs, patterns, toleranceMs) is not { } fit || ownFit is not { } mine) continue;
            if (fit >= mine + BetterMargin && fit > (better?.Agreement ?? 0)) better = new StemRhythmMatch(patterns[theirs[0]].Bar.Measure, other, fit);
        }

        return new StemRhythmSectionResult(section, patterns[own[0]].Bar.Measure, patterns[own[^1]].Bar.Measure, total == 0 ? null : (double)matched / total, worst,
            better);
    }

    // The mean agreement of the attacks of `attackBars` laid over the drums of `drumBars`, bar by bar from the first.
    private static double? Laid(List<int> attackBars, List<int> drumBars, List<Pattern> patterns, double toleranceMs)
    {
        var sum = 0.0;
        var count = 0;
        for (var i = 0; i < Math.Min(attackBars.Count, drumBars.Count); i++)
        {
            var bar = patterns[attackBars[i]];
            var (m, t) = Agree(bar.Attacks, patterns[drumBars[i]].Hits, toleranceMs / bar.LengthMs);
            if (t == 0) continue;
            sum += (double)m / t;
            count++;
        }

        return count == 0 ? null : sum / count;
    }

    // How many attacks and hits find a partner within the tolerance (in bar fractions), and how many there are.
    private static (int Matched, int Total) Agree(List<double> attacks, List<double> hits, double tolerance)
    {
        var matched = attacks.Count(a => hits.Any(h => Math.Abs(h - a) <= tolerance)) + hits.Count(h => attacks.Any(a => Math.Abs(h - a) <= tolerance));
        return (matched, attacks.Count + hits.Count);
    }

    private static List<double> Relative(IReadOnlyList<double> times, StemRhythmBar bar) =>
        [.. times.Where(t => Inside(t, bar)).Select(t => (t - bar.StartMs) / (bar.EndMs - bar.StartMs))];

    private static bool Inside(double ms, StemRhythmBar bar) => ms >= bar.StartMs && ms < bar.EndMs;

    private sealed record Pattern(StemRhythmBar Bar, List<double> Attacks, List<double> Hits, int Kicks, int Snares)
    {
        public double LengthMs => Math.Max(1, Bar.EndMs - Bar.StartMs);
    }
}
