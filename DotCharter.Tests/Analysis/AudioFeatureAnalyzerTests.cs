using DotCharter.Analysis.Features;

namespace DotCharter.Tests.Analysis;

/// <summary>
///     The audio features the MCP reads per source. On synthetic audio the onsets come back within ±10 ms of the
///     clicks, the bands tell a low thump from a high tick, and the chroma and pitch name the note of a steady sine.
/// </summary>
public sealed class AudioFeatureAnalyzerTests
{
    private const int Rate = AnalysisTestSignals.SampleRate;

    /// <summary>Clicks at uneven times, so no tempo or grid helps the picking.</summary>
    public static readonly double[] ClickSeconds = [0.25, 0.61, 0.83, 1.4, 1.52, 2.05, 2.71, 2.9, 3.333, 4.1];

    public static float[] Clicks(double seconds = 5)
    {
        var buffer = new float[(int)(seconds * Rate)];
        foreach (var t in ClickSeconds) AnalysisTestSignals.AddClick(buffer, t, 0.6f);
        return buffer;
    }

    [Fact]
    public void Onsets_of_uneven_clicks_come_back_within_10_ms()
    {
        var features = AudioFeatureAnalyzer.Analyze(Clicks(), Rate, TestContext.Current.CancellationToken);

        var onsets = features.Onsets(AudioFeatureBand.All, 0, 5000);

        Assert.Equal(ClickSeconds.Length, onsets.Count);
        for (var i = 0; i < onsets.Count; i++)
            Assert.InRange(onsets[i].TimeMs - ClickSeconds[i] * 1000, -10, 10);
        Assert.All(onsets, o => Assert.True(o.Strength > 0.5f, $"{o.TimeMs:0} ms strength {o.Strength}"));
    }

    [Fact]
    public void A_time_range_reads_only_the_onsets_inside_it()
    {
        var features = AudioFeatureAnalyzer.Analyze(Clicks(), Rate, TestContext.Current.CancellationToken);

        var onsets = features.Onsets(AudioFeatureBand.All, 1000, 2500);

        Assert.Equal([1400, 1520, 2050], onsets.Select(o => Math.Round(o.TimeMs / 10) * 10));
    }

    [Fact]
    public void The_curve_peaks_on_each_click_and_is_quiet_between()
    {
        var features = AudioFeatureAnalyzer.Analyze(Clicks(), Rate, TestContext.Current.CancellationToken);

        var curve = features.Curve(AudioFeatureBand.All, 0, 5000, 10);

        Assert.Equal(500, curve.Length);
        foreach (var t in ClickSeconds)
        {
            var step = (int)(t * 100);
            Assert.True(curve.Skip(step - 1).Take(3).Max() > 0.5f, $"no peak at {t} s");
        }

        Assert.True(curve.Skip(350).Take(50).Max() < 0.05f, "the curve is not quiet between clicks");
    }

    [Fact]
    public void The_bands_tell_a_low_thump_from_a_high_tick()
    {
        var buffer = new float[3 * Rate];
        AddPing(buffer, 0.5, 60, 0.05, 0.01);
        AddPing(buffer, 1.5, 9000, 0.004, 0.001);
        var features = AudioFeatureAnalyzer.Analyze(buffer, Rate, TestContext.Current.CancellationToken);

        var low = features.Onsets(AudioFeatureBand.Low, 0, 3000);
        var high = features.Onsets(AudioFeatureBand.High, 0, 3000);

        var shown = $"low {string.Join(", ", low.Select(o => $"{o.TimeMs:0}:{o.Strength:0.00}"))}; high {string.Join(", ", high.Select(o => $"{o.TimeMs:0}:{o.Strength:0.00}"))}";
        Assert.True(low.Count == 1 && high.Count == 1, shown);
        Assert.InRange(low[0].TimeMs, 485, 530);
        Assert.InRange(high[0].TimeMs, 1490, 1510);
    }

    [Theory]
    [InlineData(220.0, 9, 57)]
    [InlineData(329.63, 4, 64)]
    [InlineData(110.0, 9, 45)]
    public void A_steady_sine_names_its_pitch_class_and_note(double hz, int pitchClass, int midi)
    {
        var buffer = new float[2 * Rate];
        for (var i = 0; i < buffer.Length; i++) buffer[i] = 0.3f * MathF.Sin((float)(2 * Math.PI * hz * i / Rate));
        var features = AudioFeatureAnalyzer.Analyze(buffer, Rate, TestContext.Current.CancellationToken);

        var reading = features.PitchAt(500, 700);

        Assert.Equal(pitchClass, reading.PitchClass);
        Assert.Equal(midi, reading.Midi);
        Assert.True(reading.Confidence > 0.3, $"confidence {reading.Confidence}");
    }

    [Fact]
    public void A_plucked_note_with_harmonics_names_its_fundamental()
    {
        var buffer = new float[2 * Rate];
        AnalysisTestSignals.AddPluck(buffer, 0.2, 146.83, 1.5);
        var features = AudioFeatureAnalyzer.Analyze(buffer, Rate, TestContext.Current.CancellationToken);

        var reading = features.PitchAt(300, 600);

        Assert.Equal(2, reading.PitchClass);
        Assert.Equal(50, reading.Midi);
    }

    [Fact]
    public void Silence_has_no_onsets_and_no_pitch()
    {
        var features = AudioFeatureAnalyzer.Analyze(new float[Rate], Rate, TestContext.Current.CancellationToken);

        Assert.Empty(features.Onsets(AudioFeatureBand.All, 0, 1000));
        Assert.Equal(-1, features.PitchAt(0, 1000).Midi);
        Assert.Equal(-1, features.PitchAt(0, 1000).PitchClass);
    }

    private static void AddPing(float[] buffer, double startSeconds, double hz, double decaySeconds, double attackSeconds)
    {
        var start = (int)(startSeconds * Rate);
        for (var n = 0; n < (int)(0.2 * Rate) && start + n < buffer.Length; n++)
        {
            var t = (double)n / Rate;
            var attack = Math.Min(1, t / attackSeconds);
            buffer[start + n] += (float)(0.6 * attack * Math.Exp(-t / decaySeconds) * Math.Sin(2 * Math.PI * hz * t));
        }
    }
}
