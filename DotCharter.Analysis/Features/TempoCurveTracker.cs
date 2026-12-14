namespace DotCharter.Analysis.Features;

/// <summary>One tracked beat: when it falls, the local tempo there, how clearly an onset marks it (0 to 1) and how accented it is.</summary>
public readonly record struct TrackedBeat(double TimeMs, double Bpm, double Confidence, double Accent, bool IsDownbeat);

/// <summary>What <see cref="TempoCurveTracker" /> heard: the beats in time order and the bar lengths its downbeats imply.</summary>
public sealed record TempoCurve(IReadOnlyList<TrackedBeat> Beats)
{
    /// <summary>The beats per bar between each suggested downbeat and the next, in order.</summary>
    public IReadOnlyList<int> BarLengths { get; } = Bars(Beats);

    private static List<int> Bars(IReadOnlyList<TrackedBeat> beats)
    {
        var result = new List<int>();
        var last = -1;
        for (var i = 0; i < beats.Count; i++)
        {
            if (!beats[i].IsDownbeat) continue;
            if (last >= 0) result.Add(i - last);
            last = i;
        }

        return result;
    }
}

/// <summary>
///     A beat tracker that follows the tempo instead of averaging it: a dynamic programme over the onset strength
///     (<see cref="AudioFeatureAnalyzer" />) picks the chain of beats that lands on the most onset energy, where each beat
///     costs a little (so beats on silence do not pay), each interval is scored against a weak prior around 120 BPM, and
///     each change of interval from one beat to the next is penalised by its squared log ratio. A ramp changes the interval
///     a little at every beat, so it costs almost nothing and comes through as a ramp; a jump to another tempo costs much
///     more than staying, so one stray onset does not move it. Odd meters are no problem because the meter plays no part:
///     the downbeats are suggested afterwards from the accents (low-band and whole-spectrum strength at each beat), and the
///     bar lengths are simply the beats between them. Pure and deterministic.
/// </summary>
public static class TempoCurveTracker
{
    /// <summary>The longest span one track covers, which bounds the programme's memory (about 30 MB).</summary>
    public const double MaxSpanMs = 120_000;

    // What each beat costs, in units of the strength scale (1 = the 99th percentile).
    private const double BeatCost = 0.1;

    // The weight of the squared log ratio between one interval and the next.
    private const double ChangeWeight = 200;

    // The largest interval change from one beat to the next the programme considers (as a log ratio, about 12 %).
    private const double MaxChange = 0.12;

    // The weight of the squared log2 distance of a tempo from 120 BPM, per beat.
    private const double TempoPriorWeight = 0.15;

    // A beat is moved onto the strongest onset within this many frames of the chain's frame.
    private const int RefineFrames = 3;

    // A beat is a suggested downbeat when its accent is this much over the median of the beats around it.
    private const double DownbeatRatio = 1.25;
    private const int AccentRadius = 8;

    /// <summary>
    ///     Tracks the beats of <paramref name="features" /> from <paramref name="fromMs" /> to <paramref name="toMs" /> in
    ///     one band, with tempos between <paramref name="minBpm" /> and <paramref name="maxBpm" />.
    /// </summary>
    public static TempoCurve Analyze(AudioFeatureAnalyzer features, double fromMs, double toMs, AudioFeatureBand band = AudioFeatureBand.All,
        double minBpm = 50, double maxBpm = 300, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(features);
        if (!(minBpm > 0) || !(maxBpm > minBpm)) throw new ArgumentException("0 < minBpm < maxBpm required.", nameof(minBpm));
        if (toMs - fromMs > MaxSpanMs) throw new ArgumentOutOfRangeException(nameof(toMs), "the span is longer than MaxSpanMs");
        var first = features.FrameAt(fromMs);
        var last = features.FrameAt(toMs);
        var n = last - first + 1;
        var minLag = Math.Max(2, (int)Math.Ceiling(60_000 / maxBpm / AudioFeatureAnalyzer.HopMs));
        var maxLag = (int)Math.Floor(60_000 / minBpm / AudioFeatureAnalyzer.HopMs);
        if (n < 2 * minLag || maxLag <= minLag) return new TempoCurve([]);

        var raw = new float[n];
        for (var i = 0; i < n; i++) raw[i] = features.Strength(band, first + i);
        var reward = new float[n];
        for (var i = 0; i < n; i++)
            reward[i] = Math.Max(raw[i], 0.5f * Math.Max(i > 0 ? raw[i - 1] : 0, i < n - 1 ? raw[i + 1] : 0)) - (float)BeatCost;

        var chain = Chain(reward, minLag, maxLag, ct);
        if (chain.Count < 2) return new TempoCurve([]);

        var times = chain.Select(k => Refine(features, band, first + k)).ToArray();
        var beats = new List<TrackedBeat>(times.Length);
        for (var i = 0; i < times.Length; i++)
        {
            var before = i > 0 ? times[i] - times[i - 1] : times[i + 1] - times[i];
            var after = i < times.Length - 1 ? times[i + 1] - times[i] : before;
            var interval = (before + after) / 2;
            var k = features.FrameAt(times[i]);
            var peak = Peak(features, band, k);
            var around = Mean(features, band, k, (int)(interval / AudioFeatureAnalyzer.HopMs / 2));
            var confidence = peak <= 0 ? 0 : Math.Min(1, peak) * peak / (peak + around);
            var accent = Peak(features, AudioFeatureBand.Low, k) + 0.5 * Peak(features, AudioFeatureBand.All, k);
            beats.Add(new TrackedBeat(times[i], 60_000 / interval, Math.Round(confidence, 3), accent, false));
        }

        return new TempoCurve(MarkDownbeats(beats));
    }

    // The best chain of beat frames: score[k, j] is the best total of a chain whose last beat is at k and whose last
    // interval is lag minLag + j.
    private static List<int> Chain(float[] reward, int minLag, int maxLag, CancellationToken ct)
    {
        var n = reward.Length;
        var lags = maxLag - minLag + 1;
        var score = new float[(long)n * lags];
        var from = new short[(long)n * lags];
        var start = new float[n];
        for (var k = 0; k < n; k++) start[k] = reward[k];
        var prior = new float[lags];
        var logLag = new double[lags];
        for (var j = 0; j < lags; j++)
        {
            var bpm = 60_000 / ((minLag + j) * AudioFeatureAnalyzer.HopMs);
            prior[j] = (float)(TempoPriorWeight * Math.Pow(Math.Log2(bpm / 120), 2));
            logLag[j] = Math.Log(minLag + j);
        }

        // The intervals a beat with interval j may follow: within MaxChange of it.
        var lowest = new int[lags];
        var highest = new int[lags];
        for (var j = 0; j < lags; j++)
        {
            lowest[j] = Math.Max(0, (int)Math.Floor((minLag + j) * Math.Exp(-MaxChange)) - minLag);
            highest[j] = Math.Min(lags - 1, (int)Math.Ceiling((minLag + j) * Math.Exp(MaxChange)) - minLag);
        }

        var bestScore = float.NegativeInfinity;
        var bestK = -1;
        var bestJ = -1;
        for (var k = 0; k < n; k++)
        {
            if ((k & 1023) == 0) ct.ThrowIfCancellationRequested();
            for (var j = 0; j < lags; j++)
            {
                var p = k - (minLag + j);
                var cell = (long)k * lags + j;
                if (p < 0)
                {
                    score[cell] = float.NegativeInfinity;
                    continue;
                }

                // A chain may start at p, or carry on from a beat at p whose interval was close to this one.
                var best = start[p];
                short arg = -1;
                var row = (long)p * lags;
                for (var i = lowest[j]; i <= highest[j]; i++)
                {
                    var change = logLag[j] - logLag[i];
                    var s = score[row + i];
                    if (float.IsNegativeInfinity(s)) continue;
                    var v = s - (float)(ChangeWeight * change * change);
                    if (v <= best) continue;
                    best = v;
                    arg = (short)i;
                }

                var total = best + reward[k] - prior[j];
                score[cell] = total;
                from[cell] = arg;
                if (total <= bestScore) continue;
                bestScore = total;
                bestK = k;
                bestJ = j;
            }
        }

        var chain = new List<int>();
        if (bestK < 0 || bestScore <= 0) return chain;
        var at = bestK;
        var lag = bestJ;
        chain.Add(at);
        while (lag >= 0)
        {
            var previous = at - (minLag + lag);
            var next = from[(long)at * lags + lag];
            chain.Add(previous);
            at = previous;
            lag = next;
        }

        chain.Reverse();
        return chain;
    }

    // The beat's time: the strongest onset within RefineFrames of its frame, timed by the analyzer's parabola.
    private static double Refine(AudioFeatureAnalyzer features, AudioFeatureBand band, int k)
    {
        var best = k;
        for (var i = k - RefineFrames; i <= k + RefineFrames; i++)
        {
            if (features.Strength(band, i) > features.Strength(band, best)) best = i;
        }

        var a = (double)features.Strength(band, best - 1);
        var b = (double)features.Strength(band, best);
        var c = (double)features.Strength(band, best + 1);
        var d = a - 2 * b + c;
        var offset = b <= 0 || d >= 0 ? 0 : Math.Clamp(0.5 * (a - c) / d, -0.5, 0.5);
        return features.FrameTimeMs(best + offset);
    }

    private static double Peak(AudioFeatureAnalyzer features, AudioFeatureBand band, int k)
    {
        var peak = 0f;
        for (var i = k - RefineFrames; i <= k + RefineFrames; i++) peak = Math.Max(peak, features.Strength(band, i));
        return peak;
    }

    private static double Mean(AudioFeatureAnalyzer features, AudioFeatureBand band, int k, int radius)
    {
        var sum = 0.0;
        var count = 0;
        for (var i = k - radius; i <= k + radius; i++)
        {
            if (Math.Abs(i - k) <= RefineFrames) continue;
            sum += features.Strength(band, i);
            count++;
        }

        return count == 0 ? 0 : sum / count;
    }

    // Suggested downbeats: beats whose accent stands DownbeatRatio over the median of the beats around them and is the
    // largest of its two neighbours.
    private static List<TrackedBeat> MarkDownbeats(List<TrackedBeat> beats)
    {
        var result = new List<TrackedBeat>(beats.Count);
        var window = new List<double>();
        for (var i = 0; i < beats.Count; i++)
        {
            window.Clear();
            for (var j = Math.Max(0, i - AccentRadius); j <= Math.Min(beats.Count - 1, i + AccentRadius); j++) window.Add(beats[j].Accent);
            window.Sort();
            var median = window[window.Count / 2];
            var accent = beats[i].Accent;
            var isDown = accent > 0 && accent >= DownbeatRatio * median
                                    && (i == 0 || accent >= beats[i - 1].Accent)
                                    && (i == beats.Count - 1 || accent >= beats[i + 1].Accent);
            result.Add(beats[i] with { IsDownbeat = isDown });
        }

        return result;
    }
}
