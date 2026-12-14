namespace DotCharter.Analysis.Features;

/// <summary>
///     A note's attack in a stem: when its level peaks (<see cref="PeakMs" />), how loud that is (<see cref="LevelDb" />,
///     dB of full scale), how far it rose over the 50 to 15 ms before (<see cref="RiseDb" />: a plucked note rises, a
///     legato note does not), how bright it is (<see cref="BrightnessHz" />: the RMS frequency of its first 30 ms) and how
///     sharp (<see cref="SharpnessDb" />: how far the level falls from the peak to 60 to 100 ms after it).
/// </summary>
public readonly record struct StemAttack(double PeakMs, double LevelDb, double RiseDb, double BrightnessHz, double SharpnessDb);

/// <summary>
///     The level and slope energy of a stem in 2 ms blocks, read once with the rest of <see cref="StemAnalysis" />, so the
///     attack of any note is a few sums (<see cref="Read" />). The slope (first difference) weights each frequency by
///     itself, so its ratio to the level gives the RMS frequency without a spectrum. Pure and deterministic.
/// </summary>
public sealed class StemAttackEnvelope
{
    /// <summary>The block length the envelope is kept in.</summary>
    public const double BlockMs = 2;

    /// <summary>How far before and after a note's time its peak is searched.</summary>
    public const double SearchBeforeMs = 40;

    public const double SearchAfterMs = 60;

    // Quieter than this is silence and has no attack.
    private const double SilentDb = -90;

    private readonly float[] _energy;
    private readonly float[] _slope;
    private readonly int _rate;
    private readonly double _blockMs;

    private StemAttackEnvelope(float[] energy, float[] slope, int rate, int block)
    {
        _energy = energy;
        _slope = slope;
        _rate = rate;
        _blockMs = block * 1000.0 / rate;
    }

    /// <summary>The mean square level and mean square slope of each block of <paramref name="mono" />.</summary>
    public static StemAttackEnvelope Build(ReadOnlySpan<float> mono, int sampleRate)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sampleRate);
        var block = Math.Max(1, (int)Math.Round(sampleRate * BlockMs / 1000));
        var count = mono.Length / block;
        var energy = new float[count];
        var slope = new float[count];
        var previous = 0.0;
        for (var b = 0; b < count; b++)
        {
            var (e, s) = (0.0, 0.0);
            for (var i = b * block; i < (b + 1) * block; i++)
            {
                var x = float.IsFinite(mono[i]) ? mono[i] : 0.0;
                e += x * x;
                s += (x - previous) * (x - previous);
                previous = x;
            }

            energy[b] = (float)(e / block);
            slope[b] = (float)(s / block);
        }

        return new StemAttackEnvelope(energy, slope, sampleRate, block);
    }

    /// <summary>The attack nearest <paramref name="ms" />: the loudest 4 ms from 40 ms before to 60 ms after; null in silence or off the stem.</summary>
    public StemAttack? Read(double ms)
    {
        var from = Block(ms - SearchBeforeMs);
        var to = Block(ms + SearchAfterMs);
        if (from < 0 || to + 1 >= _energy.Length) return null;
        var peak = from;
        for (var b = from + 1; b <= to; b++)
        {
            if (_energy[b] + _energy[b + 1] > _energy[peak] + _energy[peak + 1]) peak = b;
        }

        var peakMs = peak * _blockMs;
        var level = Db(Mean(_energy, peakMs - 2, peakMs + 10));
        if (level < SilentDb) return null;
        var before = Db(Mean(_energy, peakMs - 50, peakMs - 15));
        var after = Db(Mean(_energy, peakMs + 60, peakMs + 100));
        return new StemAttack(peakMs, level, level - before, BrightnessHz(peakMs - 4, peakMs + 26), level - after);
    }

    // The RMS frequency over a span: a sine at f has a slope-to-level ratio of 4 sin^2(pi f / rate).
    private double BrightnessHz(double fromMs, double toMs)
    {
        var level = Mean(_energy, fromMs, toMs);
        if (level <= 0) return 0;
        var ratio = Math.Clamp(Mean(_slope, fromMs, toMs) / level, 0, 4);
        return _rate / Math.PI * Math.Asin(Math.Sqrt(ratio) / 2);
    }

    private double Mean(float[] values, double fromMs, double toMs)
    {
        var from = Math.Max(0, Block(fromMs));
        var to = Math.Min(values.Length, Block(toMs));
        if (to <= from) return 0;
        var sum = 0.0;
        for (var b = from; b < to; b++) sum += values[b];
        return sum / (to - from);
    }

    private int Block(double ms) => (int)Math.Floor(ms / _blockMs);

    private static double Db(double meanSquare) => 10 * Math.Log10(Math.Max(meanSquare, 1e-12));
}
