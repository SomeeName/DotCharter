using DotCharter.Tone.Audio.Dsp.Loudness;

namespace DotCharter.Tests.Audio.Dsp.Loudness;

/// <summary>True peak (#1598): a full-scale sine whose crests fall between samples reads 0 dBTP, not its -3 dB sample peak.</summary>
public sealed class TruePeakTests
{
    [Fact]
    public void A_peak_between_samples_is_caught()
    {
        // A quarter of the sample rate, 45 degrees off: every sample sits at +-0.707, the crests between them at 1.
        var samples = Enumerable.Range(0, 4800).Select(i => (float)Math.Sin(Math.PI / 2 * i + Math.PI / 4)).ToArray();

        Assert.Equal(-3.0, IntegratedLoudness.PeakDbfs(samples), 0.1);
        Assert.InRange(TruePeak.Dbtp(samples), -0.5, 0.3);
    }

    [Fact]
    public void Silence_reads_minus_infinity_and_a_low_sine_its_own_peak()
    {
        var low = Enumerable.Range(0, 4800).Select(i => 0.1f * (float)Math.Sin(2 * Math.PI * 100 * i / 48000)).ToArray();

        Assert.Equal(double.NegativeInfinity, TruePeak.Dbtp(new float[100]));
        Assert.Equal(-20, TruePeak.Dbtp(low), 0.2);
    }
}
