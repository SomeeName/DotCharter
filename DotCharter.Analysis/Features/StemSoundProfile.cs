using DotCharter.Core.Signal;
using JuceSharp.Dsp;

namespace DotCharter.Analysis.Features;

/// <summary>
///     A stretch of a stem summed up for tone placement: <see cref="Drive" /> (0 clean to 1 heavily driven),
///     <see cref="BrightnessHz" /> (the median spectral centroid), <see cref="Modulation" /> (0 to 1: a steady
///     wobble in level or brightness while notes ring, as chorus, tremolo or vibrato make), <see cref="Echo" /> (0 to 1:
///     the share of free-ringing plucks followed by a quieter repeat) with its median delay <see cref="EchoMs" />, the
///     median level in dBFS, and <see cref="SpectrumDb" />: the level of each of <see cref="StemSoundProfile.Bands" /> in dB
///     against all of them together, so the spectrum's shape and not its loudness.
/// </summary>
public sealed record StemSoundSummary(double Drive, double BrightnessHz, double Modulation, double Echo, double? EchoMs, double LevelDb,
    IReadOnlyList<double> SpectrumDb);

/// <summary>
///     The sound of a stem frame by frame (every <see cref="HopMs" />): level, brightness (spectral centroid), how
///     dense the spectrum is (flatness), how peaky the wave is (crest factor) and the power in five broad bands. Driven and distorted guitar fills the
///     spectrum with partials and flattens the wave's peaks, so drive reads both. Read once with the rest of
///     <see cref="StemAnalysis" />; summaries over any stretch are computed on demand. Pure and deterministic.
/// </summary>
public sealed class StemSoundProfile
{
    /// <summary>The frame step.</summary>
    public const double HopMs = 20;

    /// <summary>The broad bands <see cref="StemSoundSummary.SpectrumDb" /> reads, the same as a tone clip's summary.</summary>
    public static readonly IReadOnlyList<(string Name, double FromHz, double ToHz)> Bands =
    [
        ("low", 20, 200), ("lowMid", 200, 800), ("mid", 800, 2500), ("highMid", 2500, 6000), ("high", 6000, 20000)
    ];

    // A frame counts as sounding when it is within this many dB of the stretch's loudest frame and above the floor.
    private const double SoundingRangeDb = 35;
    private const double FloorDb = -70;
    private const double MinCentroidHz = 60;
    private const double MaxCentroidHz = 10000;
    private const double FlatnessFromHz = 100;
    private const double FlatnessToHz = 6000;

    // Plucks this close before a frame make its level and brightness move for a reason other than modulation.
    private const double PluckSettleMs = 250;
    private const double EchoFromMs = 80;
    private const double EchoToMs = 900;
    private const double EchoRiseDb = 3;

    // An onset this much quieter than the pluck before it is heard as that pluck's repeat, not a new pluck.
    private const double EchoQuieterDb = 3;

    private readonly float[] _levelDb;
    private readonly float[] _centroidHz;
    private readonly float[] _flatnessDb;
    private readonly float[] _crestDb;

    // Bands.Count powers per frame, frame after frame.
    private readonly float[] _bandPower;
    private readonly double _offsetMs;

    private StemSoundProfile(float[] levelDb, float[] centroidHz, float[] flatnessDb, float[] crestDb, float[] bandPower, double offsetMs)
    {
        _levelDb = levelDb;
        _centroidHz = centroidHz;
        _flatnessDb = flatnessDb;
        _crestDb = crestDb;
        _bandPower = bandPower;
        _offsetMs = offsetMs;
    }

    /// <summary>How many frames there are.</summary>
    public int FrameCount => _levelDb.Length;

    /// <summary>The centre of frame <paramref name="k" /> in ms.</summary>
    public double FrameMs(int k) => _offsetMs + k * HopMs;

    /// <summary>Reads every frame of <paramref name="mono" />.</summary>
    public static StemSoundProfile Analyze(ReadOnlySpan<float> mono, int sampleRate, CancellationToken ct = default)
    {
        var n = 1024;
        while (n < sampleRate * 0.04) n *= 2;
        var hop = Math.Max(1, (int)Math.Round(sampleRate * HopMs / 1000));
        var frames = mono.Length < n ? 0 : (mono.Length - n) / hop + 1;
        var level = new float[frames];
        var centroid = new float[frames];
        var flatness = new float[frames];
        var crest = new float[frames];
        var bands = new float[frames * Bands.Count];
        var spectrum = new SpectrumReader(n, sampleRate);
        for (var f = 0; f < frames; f++)
        {
            if ((f & 255) == 0) ct.ThrowIfCancellationRequested();
            var frame = mono.Slice(f * hop, n);
            var (rms, peak) = Wave(frame);
            level[f] = (float)DbMath.ToDb(rms, -180);
            crest[f] = rms > 0 ? (float)DbMath.ToDb(peak / rms, -180) : 0f;
            (centroid[f], flatness[f]) = spectrum.Read(frame, bands.AsSpan(f * Bands.Count, Bands.Count));
        }

        return new StemSoundProfile(level, centroid, flatness, crest, bands, n / 2.0 * 1000.0 / sampleRate);
    }

    /// <summary>
    ///     How driven frame <paramref name="k" /> sounds, 0 to 1: half from a flat crest (a clipped wave keeps its peaks
    ///     near its average: 6 dB and up reads clean, 2 dB fully driven), half from a dense spectrum (flatness from -50 to
    ///     -20 dB). Measured on synthetic plucks: clean four-partial plucks read 0.1, the same plucks hard-clipped 0.5.
    /// </summary>
    public double DriveAt(int k)
    {
        var crestScore = Math.Clamp((6.0 - _crestDb[k]) / 4.0, 0, 1);
        var flatScore = Math.Clamp((_flatnessDb[k] + 50.0) / 30.0, 0, 1);
        return 0.5 * crestScore + 0.5 * flatScore;
    }

    /// <summary>
    ///     The summary of <paramref name="fromMs" /> to <paramref name="toMs" />, or null when nothing sounds there.
    ///     <paramref name="plucks" /> are the stem's plucks (in time order), which the modulation and echo reads step around.
    /// </summary>
    public StemSoundSummary? Summarize(double fromMs, double toMs, IReadOnlyList<AudioOnset> plucks)
    {
        var sounding = Sounding(fromMs, toMs);
        if (sounding.Count == 0) return null;
        var drive = Median(sounding.Select(DriveAt));
        var bright = Median(sounding.Select(k => (double)_centroidHz[k]));
        var levelDb = Median(sounding.Select(k => (double)_levelDb[k]));
        var (echo, echoMs) = EchoOf(fromMs, toMs, plucks);
        return new StemSoundSummary(drive, bright, ModulationOf(sounding, plucks), echo, echoMs, levelDb, SpectrumOf(sounding));
    }

    // Each band's mean power over the sounding frames, in dB against the bands' sum.
    private double[] SpectrumOf(List<int> sounding)
    {
        var power = new double[Bands.Count];
        foreach (var k in sounding)
        {
            for (var b = 0; b < power.Length; b++) power[b] += _bandPower[k * power.Length + b];
        }

        var total = power.Sum();
        return [.. power.Select(p => total > 0 ? Math.Max(FloorDb * 2, 10 * Math.Log10(p / total + 1e-15)) : FloorDb * 2)];
    }

    /// <summary>
    ///     Where drive or brightness changes most sharply between <paramref name="fromMs" /> and <paramref name="toMs" />:
    ///     the frame with the biggest difference between the <paramref name="windowMs" /> before and after it.
    /// </summary>
    public double? SharpestChangeMs(double fromMs, double toMs, double windowMs = 1000)
    {
        var w = Math.Max(2, (int)(windowMs / HopMs));
        var (first, last) = Frames(fromMs, toMs);
        double? best = null;
        var bestScore = 0.0;
        for (var k = Math.Max(first, w); k <= Math.Min(last, FrameCount - w); k++)
        {
            var score = Math.Abs(Mean(k, k + w, DriveAt) - Mean(k - w, k, DriveAt))
                        + Math.Abs(Mean(k, k + w, LogBright) - Mean(k - w, k, LogBright));
            if (score <= bestScore) continue;
            bestScore = score;
            best = FrameMs(k);
        }

        return best;
    }

    private double LogBright(int k) => Math.Log2(Math.Max(MinCentroidHz, _centroidHz[k]));

    private double Mean(int from, int to, Func<int, double> value)
    {
        double sum = 0;
        var count = 0;
        for (var k = from; k < to; k++)
        {
            if (_levelDb[k] < FloorDb) continue;
            sum += value(k);
            count++;
        }

        return count == 0 ? 0 : sum / count;
    }

    private (int First, int Last) Frames(double fromMs, double toMs) =>
        (Math.Max(0, (int)Math.Ceiling((fromMs - _offsetMs) / HopMs)), Math.Min(FrameCount - 1, (int)Math.Floor((toMs - _offsetMs) / HopMs)));

    private List<int> Sounding(double fromMs, double toMs)
    {
        var (first, last) = Frames(fromMs, toMs);
        if (last < first) return [];
        var loudest = double.NegativeInfinity;
        for (var k = first; k <= last; k++) loudest = Math.Max(loudest, _levelDb[k]);
        var floor = Math.Max(FloorDb, loudest - SoundingRangeDb);
        var frames = new List<int>();
        for (var k = first; k <= last; k++)
        {
            if (_levelDb[k] >= floor) frames.Add(k);
        }

        return frames;
    }

    // The wobble left in level (dB) and brightness (cents) once a straight line through the 320 ms around each frame is
    // taken out (a ringing note decays in a straight line in dB). Frames shortly after a pluck are skipped.
    private double ModulationOf(List<int> sounding, IReadOnlyList<AudioOnset> plucks)
    {
        const int half = 8;
        var levelSq = 0.0;
        var centsSq = 0.0;
        var count = 0;
        var set = new HashSet<int>(sounding);
        foreach (var k in sounding)
        {
            if (k < half || k + half >= FrameCount || !set.Contains(k - half) || !set.Contains(k + half)) continue;
            if (NearPluck(plucks, FrameMs(k - half) - PluckSettleMs, FrameMs(k + half))) continue;
            levelSq += Square(Residual(k, half, i => _levelDb[i]));
            centsSq += Square(1200 * Residual(k, half, LogBright));
            count++;
        }

        if (count < 10) return 0;
        var levelScore = Math.Clamp((Math.Sqrt(levelSq / count) - 0.5) / 2.5, 0, 1);
        var centsScore = Math.Clamp((Math.Sqrt(centsSq / count) - 30) / 150, 0, 1);
        return Math.Max(levelScore, centsScore);
    }

    // The value at k minus the least-squares line through k - half to k + half: at the window's centre that line passes
    // through the window's mean, so a straight decay leaves nothing.
    private static double Residual(int k, int half, Func<int, double> value)
    {
        double sum = 0;
        for (var i = -half; i <= half; i++) sum += value(k + i);
        return value(k) - sum / (2 * half + 1);
    }

    // Each pluck with room to ring (no pluck within EchoToMs that is nearly as loud): does the level rise again by
    // EchoRiseDb? Onset strengths cannot tell a repeat from a pluck (the flux is on log magnitude), so loudness does.
    private (double Share, double? Ms) EchoOf(double fromMs, double toMs, IReadOnlyList<AudioOnset> plucks)
    {
        var lags = new List<double>();
        var eligible = 0;
        for (var i = 0; i < plucks.Count; i++)
        {
            var p = plucks[i];
            if (p.TimeMs < fromMs || p.TimeMs >= toMs) continue;
            var end = Math.Min(p.TimeMs + EchoToMs, toMs);
            var peak = PeakDb(p.TimeMs);
            if (IsRepeat(plucks, i, peak)) continue;
            for (var j = i + 1; j < plucks.Count && plucks[j].TimeMs < end; j++)
            {
                if (PeakDb(plucks[j].TimeMs) < peak - EchoQuieterDb) continue;
                end = plucks[j].TimeMs - 60;
                break;
            }

            if (end - p.TimeMs < 300) continue;
            eligible++;
            if (RiseAfter(p.TimeMs, end) is { } lag) lags.Add(lag);
        }

        return eligible == 0 ? (0, null) : ((double)lags.Count / eligible, lags.Count == 0 ? null : Median(lags));
    }

    // Whether pluck i is itself the quieter repeat of a louder pluck shortly before it.
    private bool IsRepeat(IReadOnlyList<AudioOnset> plucks, int i, double peak)
    {
        for (var j = i - 1; j >= 0 && plucks[j].TimeMs > plucks[i].TimeMs - EchoToMs; j--)
        {
            if (PeakDb(plucks[j].TimeMs) >= peak + EchoQuieterDb) return true;
        }

        return false;
    }

    // The loudest frame in the 60 ms after a time.
    private double PeakDb(double ms)
    {
        var (first, last) = Frames(ms, ms + 60);
        var peak = double.NegativeInfinity;
        for (var k = first; k <= last; k++) peak = Math.Max(peak, _levelDb[k]);
        return peak;
    }

    private double? RiseAfter(double pluckMs, double endMs)
    {
        var (first, last) = Frames(pluckMs + 40, endMs);
        var low = double.PositiveInfinity;
        for (var k = first; k <= last; k++)
        {
            low = Math.Min(low, _levelDb[k]);
            if (FrameMs(k) - pluckMs < EchoFromMs || _levelDb[k] - low < EchoRiseDb) continue;
            while (k < last && _levelDb[k + 1] > _levelDb[k]) k++;
            return FrameMs(k) - pluckMs;
        }

        return null;
    }

    private static bool NearPluck(IReadOnlyList<AudioOnset> plucks, double fromMs, double toMs)
    {
        foreach (var p in plucks)
        {
            if (p.TimeMs >= fromMs && p.TimeMs <= toMs) return true;
        }

        return false;
    }

    private static (double Rms, double Peak) Wave(ReadOnlySpan<float> frame)
    {
        double sum = 0, peak = 0;
        foreach (var v in frame)
        {
            if (!float.IsFinite(v)) continue;
            sum += v * (double)v;
            peak = Math.Max(peak, Math.Abs(v));
        }

        return (Math.Sqrt(sum / frame.Length), peak);
    }

    private static double Square(double v) => v * v;

    private static double Median(IEnumerable<double> values)
    {
        var sorted = values.Order().ToList();
        if (sorted.Count == 0) return 0;
        var mid = sorted.Count / 2;
        return sorted.Count % 2 == 1 ? sorted[mid] : (sorted[mid - 1] + sorted[mid]) / 2;
    }

    // One frame's spectral centroid and flatness (dB) through a Hann window.
    private sealed class SpectrumReader
    {
        private readonly JuceFft _fft;
        private readonly float[] _hann;
        private readonly float[] _re;
        private readonly float[] _im;
        private readonly int _size;
        private readonly double _binHz;

        public SpectrumReader(int size, int sampleRate)
        {
            _size = size;
            _fft = new JuceFft(size);
            _hann = new float[size];
            for (var i = 0; i < size; i++) _hann[i] = 0.5f - 0.5f * MathF.Cos(2f * MathF.PI * i / (size - 1));
            _re = new float[size];
            _im = new float[size];
            _binHz = (double)sampleRate / size;
        }

        public (float CentroidHz, float FlatnessDb) Read(ReadOnlySpan<float> frame, Span<float> bandPower)
        {
            for (var i = 0; i < _size; i++) _re[i] = float.IsFinite(frame[i]) ? frame[i] * _hann[i] : 0f;
            Array.Clear(_im);
            _fft.Forward(_re, _im);
            double weighted = 0, total = 0, logSum = 0, powerSum = 0;
            var bins = 0;
            for (var k = 1; k <= _size / 2; k++)
            {
                var hz = k * _binHz;
                var power = (double)_re[k] * _re[k] + (double)_im[k] * _im[k];
                var magnitude = Math.Sqrt(power);
                if (hz is >= MinCentroidHz and <= MaxCentroidHz)
                {
                    weighted += hz * magnitude;
                    total += magnitude;
                }

                for (var b = 0; b < bandPower.Length; b++)
                {
                    if (hz >= Bands[b].FromHz && hz < Bands[b].ToHz) bandPower[b] += (float)power;
                }

                if (hz is < FlatnessFromHz or > FlatnessToHz) continue;
                logSum += Math.Log(power + 1e-12);
                powerSum += power;
                bins++;
            }

            var centroid = total > 0 ? weighted / total : 0;
            var flatness = bins == 0 || powerSum <= 0 ? -100 : DbMath.ToDb(Math.Sqrt(Math.Exp(logSum / bins) / (powerSum / bins + 1e-12)), -100);
            return ((float)centroid, (float)Math.Max(-100, flatness));
        }
    }
}
