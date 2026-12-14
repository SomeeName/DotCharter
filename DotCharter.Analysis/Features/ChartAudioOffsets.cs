namespace DotCharter.Analysis.Features;

/// <summary>
///     How a stretch of chart onsets lines up with a recording's onsets: <see cref="OffsetMs" /> is audio minus chart
///     (positive: the audio comes later), or null when there is no match (too few onsets match at any shift) or the match
///     is ambiguous (another shift, at least <see cref="ChartAudioOffsets.CandidateSpacingMs" /> away, scores nearly as
///     well, as it does on a pattern that repeats). <see cref="Score" /> is the F-measure of the best shift (each chart
///     onset with a recording onset within <see cref="ChartAudioOffsets.ToleranceMs" />, against the recording onsets
///     under the shifted chart), <see cref="Confidence" /> that score times how far it stands over the runner-up.
///     <see cref="Followed" /> marks a shift picked among near-equal ones because it is nearest the hint.
/// </summary>
public sealed record OffsetMatch(double? OffsetMs, double Score, double Confidence, int ChartOnsets, int Matched, bool Ambiguous, bool Followed,
    IReadOnlyList<double> Candidates);

/// <summary>
///     Finds the shift between chart onsets and recording onsets by search, not by snapping to the nearest onset: every
///     difference between a recording onset and a chart onset within ±search is a candidate, the most common ones are
///     scored by how many onsets they line up on both sides, and the best wins only when it clearly beats every other
///     shift. So a chart several seconds off is found where the notes form a pattern, and a pattern that repeats every beat
///     says so instead of reading 0 ms. Pure and deterministic.
/// </summary>
public static class ChartAudioOffsets
{
    /// <summary>A chart onset matches a recording onset this close to it.</summary>
    public const double ToleranceMs = 30;

    /// <summary>Two shifts closer than this are the same match.</summary>
    public const double CandidateSpacingMs = 60;

    /// <summary>The F-measure a shift needs to count as a match.</summary>
    public const double MinScore = 0.5;

    /// <summary>A runner-up scoring at least this share of the best makes the match ambiguous.</summary>
    public const double AmbiguousShare = 0.85;

    private const double BinMs = 10;
    private const int MaxCandidates = 40;

    /// <summary>
    ///     The shift that best lines <paramref name="chartMs" /> up on <paramref name="audioMs" /> (both sorted) within
    ///     ±<paramref name="searchMs" />. With <paramref name="hintMs" /> (the previous stretch's shift), an ambiguous match
    ///     whose near-equal shifts include one within <see cref="CandidateSpacingMs" /> of the hint takes that one.
    /// </summary>
    public static OffsetMatch Match(IReadOnlyList<double> chartMs, IReadOnlyList<double> audioMs, double searchMs, double? hintMs = null)
    {
        ArgumentNullException.ThrowIfNull(chartMs);
        ArgumentNullException.ThrowIfNull(audioMs);
        if (chartMs.Count < 2 || audioMs.Count == 0) return new OffsetMatch(null, 0, 0, chartMs.Count, 0, false, false, []);

        var votes = new Dictionary<long, int>();
        foreach (var c in chartMs)
        {
            var lo = LowerBound(audioMs, c - searchMs);
            for (var i = lo; i < audioMs.Count && audioMs[i] <= c + searchMs; i++)
            {
                var bin = (long)Math.Round((audioMs[i] - c) / BinMs);
                votes[bin] = votes.GetValueOrDefault(bin) + 1;
            }
        }

        // The bins with the most votes (a vote in a neighbour counts too, so a shift between two bins is not split).
        var ranked = votes.Keys
            .Select(b => (Bin: b, Count: votes[b] + votes.GetValueOrDefault(b - 1) + votes.GetValueOrDefault(b + 1)))
            .OrderByDescending(v => v.Count).ThenBy(v => Math.Abs(v.Bin)).ThenBy(v => v.Bin)
            .Take(MaxCandidates * 3).ToList();
        var scored = new List<(double Lag, double Score, int Matched)>();
        foreach (var (bin, _) in ranked)
        {
            if (scored.Count >= MaxCandidates) break;
            var lag = Refine(chartMs, audioMs, bin * BinMs);
            if (scored.Any(s => Math.Abs(s.Lag - lag) < CandidateSpacingMs / 2)) continue;
            var (score, matched) = Score(chartMs, audioMs, lag);
            scored.Add((lag, score, matched));
        }

        scored.Sort((a, b) => b.Score != a.Score ? b.Score.CompareTo(a.Score) : Math.Abs(a.Lag).CompareTo(Math.Abs(b.Lag)));
        var best = scored[0];
        var runnerUp = scored.Skip(1).Where(s => Math.Abs(s.Lag - best.Lag) >= CandidateSpacingMs).Select(s => s.Score).DefaultIfEmpty(0).First();
        var near = scored.Where(s => s.Score >= AmbiguousShare * best.Score).Select(s => Math.Round(s.Lag, 1)).Take(8).ToList();
        var ambiguous = best.Score > 0 && runnerUp >= AmbiguousShare * best.Score;
        var confidence = best.Score <= 0 ? 0 : best.Score * (1 - runnerUp / best.Score);
        if (best.Score < MinScore) return new OffsetMatch(null, Math.Round(best.Score, 3), 0, chartMs.Count, best.Matched, false, false, near);
        if (!ambiguous) return new OffsetMatch(best.Lag, Math.Round(best.Score, 3), Math.Round(confidence, 3), chartMs.Count, best.Matched, false, false, near);

        if (hintMs is { } hint)
        {
            var followed = scored.Where(s => s.Score >= AmbiguousShare * best.Score && Math.Abs(s.Lag - hint) < CandidateSpacingMs)
                .OrderBy(s => Math.Abs(s.Lag - hint)).ToList();
            if (followed.Count > 0)
            {
                var (lag, score, matched) = followed[0];
                return new OffsetMatch(lag, Math.Round(score, 3), Math.Round(confidence, 3), chartMs.Count, matched, true, true, near);
            }
        }

        return new OffsetMatch(null, Math.Round(best.Score, 3), Math.Round(confidence, 3), chartMs.Count, best.Matched, true, false, near);
    }

    /// <summary>The recording onset nearest <paramref name="ms" />, or null when none is within <paramref name="withinMs" />.</summary>
    public static double? Nearest(IReadOnlyList<double> audioMs, double ms, double withinMs)
    {
        var i = LowerBound(audioMs, ms);
        double? best = null;
        foreach (var j in new[] { i - 1, i })
        {
            if (j < 0 || j >= audioMs.Count || Math.Abs(audioMs[j] - ms) > withinMs) continue;
            if (best is null || Math.Abs(audioMs[j] - ms) < Math.Abs(best.Value - ms)) best = audioMs[j];
        }

        return best;
    }

    // The shift moved to the median difference of the pairs it matches, so the answer is not held to the bin grid.
    private static double Refine(IReadOnlyList<double> chartMs, IReadOnlyList<double> audioMs, double lag)
    {
        var differences = new List<double>();
        foreach (var c in chartMs)
        {
            if (Nearest(audioMs, c + lag, ToleranceMs) is { } a) differences.Add(a - c);
        }

        if (differences.Count == 0) return lag;
        differences.Sort();
        return differences[differences.Count / 2];
    }

    private static (double Score, int Matched) Score(IReadOnlyList<double> chartMs, IReadOnlyList<double> audioMs, double lag)
    {
        var matched = chartMs.Count(c => Nearest(audioMs, c + lag, ToleranceMs) is not null);
        var from = LowerBound(audioMs, chartMs[0] + lag - ToleranceMs);
        var to = LowerBound(audioMs, chartMs[^1] + lag + ToleranceMs + 1e-9);
        var heard = to - from;
        return (Math.Min(1, 2.0 * matched / (heard + chartMs.Count)), matched);
    }

    private static int LowerBound(IReadOnlyList<double> sorted, double value)
    {
        var lo = 0;
        var hi = sorted.Count;
        while (lo < hi)
        {
            var mid = (lo + hi) / 2;
            if (sorted[mid] < value) lo = mid + 1;
            else hi = mid;
        }

        return lo;
    }
}
