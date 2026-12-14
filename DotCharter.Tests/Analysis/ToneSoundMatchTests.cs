using DotCharter.Analysis.Features;

namespace DotCharter.Tests.Analysis;

/// <summary>
///     The tone-against-recording comparison (#1597): the same notes played clean and driven against a driven recording
///     make the driven tone the closer match and tell the clean one "more gain"; a bright tone against a dark recording is
///     told "less treble"; the same sound on both sides is a match with nothing to turn.
/// </summary>
public sealed class ToneSoundMatchTests
{
    private const int Rate = AnalysisTestSignals.SampleRate;
    private const double Seconds = 8;

    [Fact]
    public void Against_a_driven_recording_the_driven_tone_is_closer_and_the_clean_one_is_told_more_gain()
    {
        var dry = Plucks(4);
        var recording = Read(Drive(dry, 12));

        var clean = ToneSoundMatch.Compare(Read(dry), recording);
        var driven = ToneSoundMatch.Compare(Read(Drive(dry, 10)), recording);

        Assert.True(driven.Distance < clean.Distance, $"driven {driven.Distance}, clean {clean.Distance}");
        Assert.Contains("more gain", clean.Directions);
        Assert.DoesNotContain(driven.Directions, d => d.EndsWith("gain", StringComparison.Ordinal));
    }

    [Fact]
    public void A_bright_tone_against_a_dark_recording_is_told_less_treble()
    {
        var bright = Plucks(16);
        var recording = Read(LowPass(bright, 400));

        var verdict = ToneSoundMatch.Compare(Read(bright), recording);

        Assert.Contains("less treble", verdict.Directions);
        Assert.DoesNotContain("more treble", verdict.Directions);
    }

    [Fact]
    public void The_same_sound_on_both_sides_is_a_match_with_nothing_to_turn()
    {
        var sound = Read(Plucks(4));

        var verdict = ToneSoundMatch.Compare(sound, sound);

        Assert.Equal(0, verdict.Distance);
        Assert.Empty(verdict.Directions);
    }

    // Plucks every 0.5 s (A2 and D3 in turn) with the given number of partials, each 1/h as loud.
    private static float[] Plucks(int partials)
    {
        var audio = new float[(int)(Seconds * Rate)];
        var i = 0;
        for (var s = 0.0; s < Seconds; s += 0.5, i++)
        {
            var hz = i % 2 == 0 ? 110 : 146.8;
            var start = (int)(s * Rate);
            for (var n = 0; n < 0.5 * Rate && start + n < audio.Length; n++)
            {
                var t = (double)n / Rate;
                var envelope = Math.Exp(-t / 0.25) * Math.Min(1, t / 0.002);
                double v = 0;
                for (var h = 1; h <= partials; h++) v += Math.Sin(2 * Math.PI * hz * h * t) / h;
                audio[start + n] += (float)(0.2 * envelope * v);
            }
        }

        return audio;
    }

    private static float[] Drive(float[] dry, float gain) => [.. dry.Select(v => 0.3f * MathF.Tanh(gain * v))];

    // Three one-pole low passes in a row.
    private static float[] LowPass(float[] input, double hz)
    {
        var a = (float)Math.Exp(-2 * Math.PI * hz / Rate);
        var output = (float[])input.Clone();
        for (var pass = 0; pass < 3; pass++)
        {
            var y = 0f;
            for (var n = 0; n < output.Length; n++) output[n] = y = (1 - a) * output[n] + a * y;
        }

        return output;
    }

    private static StemSoundSummary Read(float[] audio) =>
        StemAnalysis.Analyze(audio, Rate, ct: TestContext.Current.CancellationToken).SoundOf(0, Seconds * 1000)!;
}
