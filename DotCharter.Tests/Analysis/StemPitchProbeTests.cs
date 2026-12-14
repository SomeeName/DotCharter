using DotCharter.Analysis.Features;

namespace DotCharter.Tests.Analysis;

/// <summary>
///     The pitch probe on synthetic stems: a steady note is the best of its neighbours, its octaves and a semitone next to
///     it, and is measured within a few cents; a slide-in two semitones up starts low and settles on its target.
/// </summary>
public sealed class StemPitchProbeTests
{
    private const int Rate = AnalysisTestSignals.SampleRate;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void A_steady_note_ranks_first_and_is_measured_in_cents()
    {
        var audio = new float[2 * Rate];
        AnalysisTestSignals.AddPluck(audio, 0.25, StemPitchTrack.Hz(45), 1.2);
        var stem = StemAnalysis.Analyze(audio, Rate, ct: Ct);

        var ranked = StemPitchProbe.Rank(stem.Pitch, 280, 430, [33, 44, 45, 46, 57]);
        var measured = StemPitchProbe.Measure(stem, 280, 430);

        Assert.Equal(45, ranked[0].Midi);
        Assert.Equal(0, ranked[0].Db);
        Assert.Equal(1, ranked[0].Rank);
        Assert.All(ranked.Skip(1), c => Assert.True(c.Db < -3, $"{c}"));
        Assert.NotNull(measured);
        Assert.InRange(measured.Midi, 44.9, 45.1);
    }

    [Fact]
    public void Of_two_close_candidates_the_played_one_wins()
    {
        var audio = new float[2 * Rate];
        AnalysisTestSignals.AddPluck(audio, 0.25, StemPitchTrack.Hz(40), 1.2);
        var stem = StemAnalysis.Analyze(audio, Rate, ct: Ct);

        var ranked = StemPitchProbe.Rank(stem.Pitch, 280, 430, [41, 40]);

        Assert.Equal([40, 41], ranked.Select(c => c.Midi));
        Assert.True(ranked[1].Db < -3, $"{ranked[1]}");
    }

    [Fact]
    public void A_slide_in_two_semitones_up_starts_low_and_settles_on_the_target()
    {
        var audio = new float[2 * Rate];
        AddGlide(audio, 0.25, 43, 45, 0.15, 1.0);
        var stem = StemAnalysis.Analyze(audio, Rate, ct: Ct);

        var steps = StemPitchProbe.Glide(stem, 250);

        var voiced = steps.Where(s => s.Midi is not null).Select(s => s.Midi!.Value).ToList();
        Assert.True(voiced.Count >= 12, $"{voiced.Count} voiced steps");
        Assert.InRange(voiced[0], 42.6, 44.0);
        Assert.All(voiced.TakeLast(5), m => Assert.InRange(m, 44.8, 45.2));
        Assert.Equal(16, steps.Count); // 0 to 300 ms in 20 ms steps
    }

    [Theory]
    [InlineData("40", 40)]
    [InlineData("E2", 40)]
    [InlineData("F#2", 42)]
    [InlineData("Bb1", 34)]
    [InlineData("c4", 60)]
    [InlineData("H2", null)]
    [InlineData("E", null)]
    public void Notes_parse_as_MIDI_numbers_or_names(string text, int? midi) => Assert.Equal(midi, StemPitchProbe.ParseNote(text));

    /// <summary>A plucked note (four partials) whose pitch glides from one note to another, then holds.</summary>
    internal static void AddGlide(float[] buffer, double startSeconds, double fromMidi, double toMidi, double glideSeconds, double durationSeconds)
    {
        double[] partials = [1.0, 0.45, 0.28, 0.15];
        var start = (int)(startSeconds * Rate);
        var phase = 0.0;
        for (var n = 0; n < (int)(durationSeconds * Rate) && start + n < buffer.Length; n++)
        {
            var t = (double)n / Rate;
            var midi = t >= glideSeconds ? toMidi : fromMidi + (toMidi - fromMidi) * t / glideSeconds;
            phase += 2 * Math.PI * StemPitchTrack.Hz(midi) / Rate;
            var envelope = Math.Exp(-t / 0.5) * Math.Min(1, t / 0.002);
            var sample = 0.0;
            for (var h = 0; h < partials.Length; h++) sample += partials[h] * Math.Sin((h + 1) * phase);
            buffer[start + n] += (float)(0.3 * envelope * sample);
        }
    }
}
