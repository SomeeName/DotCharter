using DotCharter.Analysis.Features;

namespace DotCharter.Tests.Analysis;

/// <summary>
///     The tempo curve on synthetic click tracks: a linear ramp from 165 to 230 BPM over five bars of 6/4 is tracked beat
///     for beat within ±15 ms with a BPM curve that rises steadily; bars of 5/4 and 6/4 come back as bars of five and six
///     beats; a steady 120 BPM track reads 120, not its half or double.
/// </summary>
public sealed class TempoCurveTrackerTests
{
    private const int Rate = AnalysisTestSignals.SampleRate;

    /// <summary>Clicks at the given times; every beat that starts a bar also gets a low thump, as a kick drum would.</summary>
    public static float[] ClickTrack(IReadOnlyList<double> seconds, IReadOnlySet<int> downbeats, double length)
    {
        var buffer = new float[(int)(length * Rate)];
        for (var i = 0; i < seconds.Count; i++)
        {
            AnalysisTestSignals.AddClick(buffer, seconds[i], 0.5f);
            if (downbeats.Contains(i)) AddThump(buffer, seconds[i]);
        }

        return buffer;
    }

    /// <summary>Beat times of a tempo that rises linearly per beat from <paramref name="fromBpm" /> to <paramref name="toBpm" />.</summary>
    public static List<double> Ramp(double startSeconds, int beats, double fromBpm, double toBpm)
    {
        var times = new List<double> { startSeconds };
        for (var i = 1; i < beats; i++)
        {
            var bpm = fromBpm + (toBpm - fromBpm) * (i - 1) / (beats - 2);
            times.Add(times[^1] + 60 / bpm);
        }

        return times;
    }

    [Fact]
    public void A_linear_ramp_in_six_four_is_tracked_within_15_ms_and_its_tempo_rises_steadily()
    {
        var clicks = Ramp(0.5, 30, 165, 230);
        var downbeats = Enumerable.Range(0, 5).Select(b => b * 6).ToHashSet();
        var audio = ClickTrack(clicks, downbeats, clicks[^1] + 1.0);
        var features = AudioFeatureAnalyzer.Analyze(audio, Rate, TestContext.Current.CancellationToken);

        var curve = TempoCurveTracker.Analyze(features, 0, features.DurationMs, ct: TestContext.Current.CancellationToken);

        var beats = curve.Beats;
        Assert.Equal(clicks.Count, beats.Count);
        for (var i = 0; i < beats.Count; i++) Assert.InRange(beats[i].TimeMs - clicks[i] * 1000, -15, 15);
        Assert.InRange(beats[1].Bpm, 160, 172);
        Assert.InRange(beats[^2].Bpm, 222, 236);
        for (var i = 2; i < beats.Count - 1; i++)
            Assert.True(beats[i].Bpm >= beats[i - 1].Bpm - 2, $"the tempo falls at beat {i + 1}: {beats[i - 1].Bpm:0.0} -> {beats[i].Bpm:0.0}");
        Assert.Equal([6, 6, 6, 6], curve.BarLengths);
        Assert.True(beats[0].IsDownbeat);
    }

    [Fact]
    public void Bars_of_five_and_six_come_back_as_bars_of_five_and_six()
    {
        int[] bars = [5, 6, 5, 6, 5];
        var clicks = Enumerable.Range(0, bars.Sum()).Select(i => 0.4 + i * 60.0 / 165).ToList();
        var downbeats = new HashSet<int>();
        var at = 0;
        foreach (var bar in bars)
        {
            downbeats.Add(at);
            at += bar;
        }

        var audio = ClickTrack(clicks, downbeats, clicks[^1] + 1.0);
        var features = AudioFeatureAnalyzer.Analyze(audio, Rate, TestContext.Current.CancellationToken);

        var curve = TempoCurveTracker.Analyze(features, 0, features.DurationMs, ct: TestContext.Current.CancellationToken);

        Assert.Equal(clicks.Count, curve.Beats.Count);
        Assert.True(curve.BarLengths.SequenceEqual([5, 6, 5, 6]), string.Join(" ", curve.Beats.Select(b => $"{b.Accent:0.00}{(b.IsDownbeat ? "*" : "")}")));
        Assert.All(curve.Beats.Skip(1).SkipLast(1), b => Assert.InRange(b.Bpm, 162, 168));
    }

    [Fact]
    public void A_steady_track_reads_its_own_tempo_not_half_or_double()
    {
        var clicks = Enumerable.Range(0, 24).Select(i => 0.3 + i * 0.5).ToList();
        var audio = ClickTrack(clicks, new HashSet<int>(), clicks[^1] + 1.0);
        var features = AudioFeatureAnalyzer.Analyze(audio, Rate, TestContext.Current.CancellationToken);

        var curve = TempoCurveTracker.Analyze(features, 0, features.DurationMs, ct: TestContext.Current.CancellationToken);

        Assert.Equal(clicks.Count, curve.Beats.Count);
        Assert.All(curve.Beats, b => Assert.InRange(b.Bpm, 119, 121));
        Assert.All(curve.Beats, b => Assert.True(b.Confidence > 0.5, $"confidence {b.Confidence}"));
        Assert.Empty(curve.BarLengths);
    }

    [Fact]
    public void Silence_has_no_beats()
    {
        var features = AudioFeatureAnalyzer.Analyze(new float[5 * Rate], Rate, TestContext.Current.CancellationToken);

        Assert.Empty(TempoCurveTracker.Analyze(features, 0, features.DurationMs, ct: TestContext.Current.CancellationToken).Beats);
    }

    private static void AddThump(float[] buffer, double startSeconds)
    {
        var start = (int)(startSeconds * Rate);
        for (var n = 0; n < (int)(0.15 * Rate) && start + n < buffer.Length; n++)
        {
            var t = (double)n / Rate;
            var attack = Math.Min(1, t / 0.003);
            buffer[start + n] += (float)(0.7 * attack * Math.Exp(-t / 0.04) * Math.Sin(2 * Math.PI * 60 * t));
        }
    }
}
