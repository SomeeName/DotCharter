using DotCharter.Core.Signal;

namespace DotCharter.Analysis.Features;

/// <summary>A pitch measured in a short window: a fractional MIDI note and how clearly the window repeats (0 to 1).</summary>
public readonly record struct StemFineReading(double Midi, double Clarity);

/// <summary>
///     A fine pitch reading (YIN) for the moments the semitone track is too coarse: a probe that needs cents, or the
///     shape of a slide in 20 ms steps. The stem is low-passed and decimated once to about <see cref="TargetRate" /> Hz
///     (bass and guitar fundamentals sit far below its Nyquist), and each reading is computed on demand over a short
///     window. Pure and deterministic.
/// </summary>
public static class StemFinePitch
{
    /// <summary>The rate the stem is decimated to (an integer factor of the source rate, so at least this).</summary>
    public const int TargetRate = 11025;

    /// <summary>The lowest and highest pitch a reading considers.</summary>
    public const double MinHz = 30;

    public const double MaxHz = 1400;

    /// <summary>The YIN threshold: the first lag whose normalised difference dips under it is the period.</summary>
    public const double Threshold = 0.15;

    // A window whose best normalised difference is above this holds nothing periodic.
    private const double Aperiodic = 0.4;

    // Quieter than this (RMS) is silence.
    private const double SilentRms = 1e-4;

    /// <summary>The stem low-passed (windowed sinc) and decimated by the largest integer factor that keeps the rate at or above <see cref="TargetRate" />.</summary>
    public static (float[] Audio, int Rate) Decimate(ReadOnlySpan<float> mono, int sampleRate)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sampleRate);
        var factor = Math.Max(1, sampleRate / TargetRate);
        if (factor == 1) return (mono.ToArray(), sampleRate);

        const int half = 32;
        var cutoff = 0.45 / factor;
        var taps = new float[2 * half + 1];
        var sum = 0.0;
        for (var k = -half; k <= half; k++)
        {
            var sinc = k == 0 ? 2 * cutoff : Math.Sin(2 * Math.PI * cutoff * k) / (Math.PI * k);
            var weight = 0.54 + 0.46 * Math.Cos(Math.PI * k / half);
            taps[k + half] = (float)(sinc * weight);
            sum += sinc * weight;
        }

        for (var k = 0; k < taps.Length; k++) taps[k] = (float)(taps[k] / sum);
        var output = new float[mono.Length / factor];
        for (var i = 0; i < output.Length; i++)
        {
            var centre = i * factor;
            var acc = 0f;
            for (var k = -half; k <= half; k++)
            {
                var s = centre + k;
                if (s < 0 || s >= mono.Length) continue;
                var v = mono[s];
                if (float.IsFinite(v)) acc += v * taps[k + half];
            }

            output[i] = acc;
        }

        return (output, sampleRate / factor);
    }

    /// <summary>
    ///     The pitch of the window that starts at <paramref name="fromMs" /> and integrates over <paramref name="windowMs" />
    ///     (at least one period of <see cref="MinHz" />), or null for silence, nothing periodic, or a window off the audio.
    ///     <paramref name="minHz" /> (at least <see cref="MinHz" />) bounds the lowest pitch considered, which makes a reading
    ///     of a known note cheaper and keeps it off the octave below.
    /// </summary>
    public static StemFineReading? Measure(ReadOnlySpan<float> audio, int rate, double fromMs, double windowMs = 40, double minHz = MinHz)
    {
        var tauMax = (int)Math.Ceiling(rate / Math.Max(MinHz, minHz));
        var tauMin = Math.Max(2, (int)Math.Floor(rate / MaxHz));
        var w = Math.Max(tauMax, (int)Math.Round(windowMs * rate / 1000.0));
        var start = (int)Math.Round(fromMs * rate / 1000.0);
        if (start < 0 || start + w + tauMax + 1 > audio.Length) return null;
        var x = audio.Slice(start, w + tauMax + 1);
        var energy = 0.0;
        for (var i = 0; i < w; i++) energy += x[i] * (double)x[i];
        if (Math.Sqrt(energy / w) < SilentRms) return null;

        var cmnd = NormalisedDifference(x, w, tauMax);
        var tau = PickPeriod(cmnd, tauMin, tauMax);
        if (tau < 0) return null;
        var refined = Parabola(cmnd, tau);
        var hz = rate / refined;
        return hz is < MinHz or > MaxHz ? null : new StemFineReading(DbMath.HzToMidi(hz), Math.Clamp(1 - cmnd[tau], 0, 1));
    }

    // The cumulative mean normalised difference d'(tau) of YIN; d'(0) = 1.
    private static double[] NormalisedDifference(ReadOnlySpan<float> x, int w, int tauMax)
    {
        var d = new double[tauMax + 1];
        d[0] = 1;
        var running = 0.0;
        for (var tau = 1; tau <= tauMax; tau++)
        {
            var sum = 0.0;
            for (var j = 0; j < w; j++)
            {
                var diff = x[j] - (double)x[j + tau];
                sum += diff * diff;
            }

            running += sum;
            d[tau] = running <= 0 ? 1 : sum * tau / running;
        }

        return d;
    }

    // The first dip under the threshold, walked down to its bottom; else the deepest dip when it is periodic enough.
    private static int PickPeriod(double[] d, int tauMin, int tauMax)
    {
        for (var tau = tauMin; tau <= tauMax; tau++)
        {
            if (d[tau] >= Threshold) continue;
            while (tau + 1 <= tauMax && d[tau + 1] < d[tau]) tau++;
            return tau;
        }

        var best = tauMin;
        for (var tau = tauMin + 1; tau <= tauMax; tau++)
        {
            if (d[tau] < d[best]) best = tau;
        }

        return d[best] <= Aperiodic ? best : -1;
    }

    private static double Parabola(double[] d, int tau)
    {
        if (tau <= 0 || tau + 1 >= d.Length) return tau;
        var (a, b, c) = (d[tau - 1], d[tau], d[tau + 1]);
        var denominator = a - 2 * b + c;
        return denominator <= 0 ? tau : tau + 0.5 * (a - c) / denominator;
    }
}
