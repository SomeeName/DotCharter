namespace DotCharter.Tone.Audio.Dsp.Loudness;

/// <summary>
///     True peak in dBTP, after ITU-R BS.1770: the signal upsampled four times (a 48-tap windowed-sinc interpolator
///     per phase) and the largest absolute value read, so a peak that falls BETWEEN two samples is caught. A sample
///     peak can read up to about 3 dB under it. Pure analysis of a render, never on the audio path.
/// </summary>
public static class TruePeak
{
    private const int Factor = 4;
    private const int TapsPerPhase = 12;
    private static readonly double[][] Phases = BuildPhases();

    /// <summary>The true peak of <paramref name="mono" /> in dBTP (-inf for silence). Never below the sample peak.</summary>
    public static double Dbtp(ReadOnlySpan<float> mono)
    {
        var peak = 0.0;
        foreach (var v in mono) peak = Math.Max(peak, Math.Abs(v));
        const int half = TapsPerPhase / 2;
        for (var n = 0; n < mono.Length; n++)
        {
            for (var p = 1; p < Factor; p++)
            {
                var taps = Phases[p];
                var sum = 0.0;
                for (var t = 0; t < TapsPerPhase; t++)
                {
                    var i = n - half + 1 + t;
                    if ((uint)i < (uint)mono.Length) sum += taps[t] * mono[i];
                }

                peak = Math.Max(peak, Math.Abs(sum));
            }
        }

        return peak > 0 ? DotCharter.Core.Signal.DbMath.ToDb(peak, double.NegativeInfinity) : double.NegativeInfinity;
    }

    /// <summary>Phase p estimates the signal at n + p / 4 from samples n - 5 .. n + 6 (a Hann-windowed sinc).</summary>
    private static double[][] BuildPhases()
    {
        var phases = new double[Factor][];
        const int half = TapsPerPhase / 2;
        for (var p = 0; p < Factor; p++)
        {
            phases[p] = new double[TapsPerPhase];
            for (var t = 0; t < TapsPerPhase; t++)
            {
                var x = t - half + 1 - (double)p / Factor; // sample offset from the estimated point
                var sinc = Math.Abs(x) < 1e-12 ? 1 : Math.Sin(Math.PI * x) / (Math.PI * x);
                var window = 0.5 + 0.5 * Math.Cos(Math.PI * x / (half + 1));
                phases[p][t] = sinc * window;
            }
        }

        return phases;
    }
}
