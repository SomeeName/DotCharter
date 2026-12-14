using DotCharter.Analysis.BeatMap;
using DotCharter.Core.Signal;
using JuceSharp.Dsp;

namespace DotCharter.Analysis.Features;

/// <summary>The frequency bands the onset strength is read in.</summary>
public enum AudioFeatureBand
{
    /// <summary>The whole spectrum.</summary>
    All,

    /// <summary>Below 150 Hz: kick drum and bass.</summary>
    Low,

    /// <summary>150 Hz to 2 kHz: the body of guitars, keys and voices, and pick attacks.</summary>
    Mid,

    /// <summary>Above 5 kHz: hi-hats, cymbals and the click of an attack.</summary>
    High
}

/// <summary>One picked onset: when it is heard and how strong it is (1 = the recording's 99th percentile).</summary>
public readonly record struct AudioOnset(double TimeMs, float Strength);

/// <summary>
///     What a recording holds at a time: its 12-bin chroma (index 0 is C, unit length, all zeros for silence) and the
///     note a harmonic sum picks there (<see cref="Midi" /> -1 when nothing pitched is heard).
/// </summary>
public sealed record AudioPitchReading(float[] Chroma, int PitchClass, int Midi, double Confidence);

/// <summary>
///     Reads a recording the way a charter listens to it: a spectral-flux onset strength every <see cref="HopMs" /> ms
///     over the whole spectrum and in three bands (<see cref="AudioFeatureBand" />), with peaks picked as onsets, and
///     every <see cref="PitchHopMs" /> ms a chroma frame and a pitch estimate. A spectrum shows each attack even where a
///     distorted guitar fills the waveform. The whole spectrum uses the rise of log magnitude, which hears a quiet attack
///     as well as a loud one; the three bands use the rise of square-root magnitude, so a click's faint spread into the
///     low bins does not read like a kick. Pure and deterministic; the whole recording is read once and the reads after
///     that are cheap.
/// </summary>
public sealed class AudioFeatureAnalyzer
{
    /// <summary>The onset-strength frames are this far apart.</summary>
    public const double HopMs = 5;

    /// <summary>The chroma and pitch frames are this far apart.</summary>
    public const double PitchHopMs = 50;

    /// <summary>The upper edge of <see cref="AudioFeatureBand.Low" />.</summary>
    public const double LowBandHz = 150;

    /// <summary>The upper edge of <see cref="AudioFeatureBand.Mid" />.</summary>
    public const double MidBandHz = 2000;

    /// <summary>The lower edge of <see cref="AudioFeatureBand.High" />.</summary>
    public const double HighBandHz = 5000;

    /// <summary>The lowest and highest notes the pitch estimate considers (E1 to C7).</summary>
    public const int MinMidi = 28;

    public const int MaxMidi = 96;

    private const int FluxFftSize = 1024;
    private const int PitchFftSize = 4096;
    private const int Harmonics = 5;
    private const double ChromaMinHz = 70;
    private const double ChromaMaxHz = 2500;

    // The summed square-root magnitude under which a pitch frame is taken as silence.
    private const double MinPitchEnergy = 1.0;

    // A flux frame peaks once an attack is past the middle of its window; this moves the frame's time onto the attack.
    // Measured on the click fixture of AudioFeatureAnalyzerTests.
    private const double PeakLeadMs = RecordingAlignmentFeatures.FluxPeakLeadMs;

    // Peak picking: a peak is the largest value within PeakRadius frames, above the local median by PeakDelta and above
    // MinStrength.
    private const int PeakRadius = 6;
    private const int MedianRadius = 100;
    private const float PeakDelta = 0.1f;
    private const float MinStrength = 0.12f;

    private readonly float[][] _bands;
    private readonly float[][] _chroma;
    private readonly int[] _midi;
    private readonly float[] _pitchConfidence;
    private readonly int _hop;

    private AudioFeatureAnalyzer(int sampleRate, int samples, int hop, float[][] bands, float[][] chroma, int[] midi, float[] pitchConfidence)
    {
        SampleRate = sampleRate;
        DurationMs = samples * 1000.0 / sampleRate;
        _hop = hop;
        _bands = bands;
        _chroma = chroma;
        _midi = midi;
        _pitchConfidence = pitchConfidence;
    }

    public int SampleRate { get; }

    /// <summary>How long the recording is.</summary>
    public double DurationMs { get; }

    /// <summary>How many onset-strength frames there are.</summary>
    public int FrameCount => _bands[0].Length;

    /// <summary>Reads <paramref name="mono" /> once: the band fluxes, the chroma and the pitch frames.</summary>
    public static AudioFeatureAnalyzer Analyze(ReadOnlySpan<float> mono, int sampleRate, CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sampleRate);
        var hop = Math.Max(1, (int)Math.Round(sampleRate * HopMs / 1000.0));
        var bands = Flux(mono, sampleRate, hop, ct);
        var pitchFrames = Math.Max(1, (int)Math.Ceiling(mono.Length * 1000.0 / sampleRate / PitchHopMs));
        var (chroma, midi, confidence) = Pitch(mono, sampleRate, pitchFrames, ct);
        return new AudioFeatureAnalyzer(sampleRate, mono.Length, hop, bands, chroma, midi, confidence);
    }

    /// <summary>The time frame <paramref name="k" /> stands for, in ms.</summary>
    public double FrameTimeMs(double k) => (k * _hop + FluxFftSize / 2.0) * 1000.0 / SampleRate + PeakLeadMs;

    /// <summary>The frame nearest a time, clamped to the recording.</summary>
    public int FrameAt(double timeMs) =>
        Math.Clamp((int)Math.Round(((timeMs - PeakLeadMs) * SampleRate / 1000.0 - FluxFftSize / 2.0) / _hop), 0, Math.Max(0, FrameCount - 1));

    /// <summary>The onset strength of one band at frame <paramref name="k" />.</summary>
    public float Strength(AudioFeatureBand band, int k) => k >= 0 && k < FrameCount ? _bands[(int)band][k] : 0f;

    /// <summary>
    ///     The onset strength of one band from <paramref name="fromMs" /> to <paramref name="toMs" /> on a grid of
    ///     <paramref name="hopMs" /> (at least <see cref="HopMs" />): each value is the largest frame in its step, so no
    ///     attack falls between two steps.
    /// </summary>
    public float[] Curve(AudioFeatureBand band, double fromMs, double toMs, double hopMs)
    {
        hopMs = Math.Max(HopMs, hopMs);
        var steps = Math.Max(0, (int)Math.Ceiling((toMs - fromMs) / hopMs));
        var values = new float[steps];
        var series = _bands[(int)band];
        for (var s = 0; s < steps; s++)
        {
            var a = FrameAt(fromMs + s * hopMs);
            var b = FrameAt(fromMs + (s + 1) * hopMs) - 1;
            var max = 0f;
            for (var k = a; k <= Math.Max(a, b) && k < series.Length; k++) max = Math.Max(max, series[k]);
            values[s] = max;
        }

        return values;
    }

    /// <summary>
    ///     The onsets of one band between two times: each a peak of the strength that is the largest within 30 ms, rises
    ///     over the median of the second around it and is at least <see cref="MinStrength" />; its time is refined
    ///     between frames by a parabola through the peak.
    /// </summary>
    public IReadOnlyList<AudioOnset> Onsets(AudioFeatureBand band, double fromMs, double toMs, float minStrength = MinStrength)
    {
        var series = _bands[(int)band];
        var result = new List<AudioOnset>();
        if (series.Length == 0) return result;
        var window = new List<float>(2 * MedianRadius + 1);
        for (var k = FrameAt(fromMs); k <= FrameAt(toMs) && k < series.Length; k++)
        {
            var v = series[k];
            if (v < minStrength || !IsPeak(series, k)) continue;
            window.Clear();
            for (var j = Math.Max(0, k - MedianRadius); j <= Math.Min(series.Length - 1, k + MedianRadius); j++) window.Add(series[j]);
            window.Sort();
            if (v < window[window.Count / 2] + PeakDelta) continue;
            var time = FrameTimeMs(k + Vertex(series, k));
            if (time >= fromMs && time < toMs) result.Add(new AudioOnset(time, v));
        }

        return result;
    }

    /// <summary>
    ///     The chroma and pitch heard from <paramref name="fromMs" /> to <paramref name="toMs" />: the chroma frames in
    ///     that span averaged, the strongest pitch class, and the note most of the pitch frames there pick (weighted by
    ///     how clearly each picks it).
    /// </summary>
    public AudioPitchReading PitchAt(double fromMs, double toMs)
    {
        var first = Math.Clamp((int)Math.Floor(fromMs / PitchHopMs), 0, _chroma.Length - 1);
        var last = Math.Clamp((int)Math.Ceiling(toMs / PitchHopMs) - 1, first, _chroma.Length - 1);
        var sum = new double[12];
        var votes = new Dictionary<int, double>();
        for (var f = first; f <= last; f++)
        {
            for (var i = 0; i < 12; i++) sum[i] += _chroma[f][i];
            if (_midi[f] < 0) continue;
            votes[_midi[f]] = votes.GetValueOrDefault(_midi[f]) + _pitchConfidence[f];
        }

        var chroma = RecordingAlignmentFeatures.UnitChroma(sum, 1e-6);
        var pitchClass = -1;
        for (var i = 0; i < 12; i++)
        {
            if (chroma[i] > 0 && (pitchClass < 0 || chroma[i] > chroma[pitchClass])) pitchClass = i;
        }

        var midi = -1;
        var best = 0.0;
        var total = 0.0;
        foreach (var (note, weight) in votes.OrderBy(v => v.Key))
        {
            total += weight;
            if (weight <= best) continue;
            best = weight;
            midi = note;
        }

        var frames = last - first + 1;
        return new AudioPitchReading(chroma, pitchClass, midi, midi < 0 ? 0 : Math.Round(best / frames, 3));
    }

    private static bool IsPeak(float[] series, int k)
    {
        var v = series[k];
        for (var j = Math.Max(0, k - PeakRadius); j <= Math.Min(series.Length - 1, k + PeakRadius); j++)
        {
            if (series[j] > v || (series[j] == v && j < k)) return false;
        }

        return true;
    }

    // The offset (-0.5 to 0.5 frames) of the top of a parabola through a peak and its neighbours.
    private static double Vertex(float[] series, int k)
    {
        if (k == 0 || k == series.Length - 1) return 0;
        var a = (double)series[k - 1];
        var b = (double)series[k];
        var c = (double)series[k + 1];
        var d = a - 2 * b + c;
        return d >= 0 ? 0 : Math.Clamp(0.5 * (a - c) / d, -0.5, 0.5);
    }

    private static float[][] Flux(ReadOnlySpan<float> mono, int sampleRate, int hop, CancellationToken ct)
    {
        const int n = FluxFftSize;
        var frames = mono.Length < n ? 0 : (mono.Length - n) / hop + 1;
        var bands = new float[4][];
        for (var b = 0; b < 4; b++) bands[b] = new float[frames];
        if (frames == 0) return bands;

        var fft = new JuceFft(n);
        var hann = new float[n];
        for (var i = 0; i < n; i++) hann[i] = 0.5f - 0.5f * MathF.Cos(2f * MathF.PI * i / (n - 1));
        var band = new int[n / 2 + 1];
        for (var k = 1; k <= n / 2; k++)
        {
            var hz = (double)k * sampleRate / n;
            band[k] = hz < LowBandHz ? (int)AudioFeatureBand.Low
                : hz < MidBandHz ? (int)AudioFeatureBand.Mid
                : hz >= HighBandHz ? (int)AudioFeatureBand.High
                : -1;
        }

        var re = new float[n];
        var im = new float[n];
        var previous = new float[n / 2 + 1];
        var current = new float[n / 2 + 1];
        var previousRoot = new float[n / 2 + 1];
        var currentRoot = new float[n / 2 + 1];
        var sums = new double[4];
        for (var f = 0; f < frames; f++)
        {
            if ((f & 255) == 0) ct.ThrowIfCancellationRequested();
            var start = f * hop;
            for (var i = 0; i < n; i++)
            {
                var v = mono[start + i];
                re[i] = float.IsFinite(v) ? v * hann[i] : 0f;
            }

            Array.Clear(im);
            fft.Forward(re, im);
            Array.Clear(sums);
            for (var k = 1; k <= n / 2; k++)
            {
                var magnitude = MathF.Sqrt(re[k] * re[k] + im[k] * im[k]);
                current[k] = MathF.Log(1f + 10f * magnitude);
                currentRoot[k] = MathF.Sqrt(magnitude);
                if (f == 0) continue;
                var d = current[k] - previous[k];
                if (d > 0) sums[0] += d;
                var rise = currentRoot[k] - previousRoot[k];
                if (band[k] > 0 && rise > 0) sums[band[k]] += rise;
            }

            for (var b = 0; b < 4; b++) bands[b][f] = (float)sums[b];
            (previous, current) = (current, previous);
            (previousRoot, currentRoot) = (currentRoot, previousRoot);
        }

        foreach (var series in bands) Normalise(series);
        return bands;
    }

    // Scales a series so its 99th percentile of non-zero values is 1; a silent series stays zero.
    private static void Normalise(float[] series)
    {
        var active = series.Where(v => v > 0).Order().ToArray();
        if (active.Length == 0) return;
        var level = active[Math.Min(active.Length - 1, (int)(active.Length * 0.99))];
        if (level <= 0) return;
        for (var i = 0; i < series.Length; i++) series[i] /= level;
    }

    // Per pitch frame: the chroma (the square-root magnitude of 70 Hz to 2.5 kHz folded onto the 12 pitch classes, each
    // bin shared by its two nearest semitones), the note whose first harmonics hold the most magnitude, and how far it
    // stands above the median candidate (0 to 1); -1 and no chroma for a frame with too little energy to name a note.
    private static (float[][] Chroma, int[] Midi, float[] Confidence) Pitch(ReadOnlySpan<float> mono, int sampleRate, int frames, CancellationToken ct)
    {
        const int n = PitchFftSize;
        var chroma = new float[frames][];
        var midi = new int[frames];
        var confidence = new float[frames];
        var bins = new double[12];
        var fft = new JuceFft(n);
        var hann = new float[n];
        for (var i = 0; i < n; i++) hann[i] = 0.5f - 0.5f * MathF.Cos(2f * MathF.PI * i / (n - 1));
        var re = new float[n];
        var im = new float[n];
        var mag = new double[n / 2 + 1];
        var scores = new double[MaxMidi - MinMidi + 1];
        var binHz = (double)sampleRate / n;
        for (var f = 0; f < frames; f++)
        {
            if ((f & 255) == 0) ct.ThrowIfCancellationRequested();
            var centre = (long)Math.Round((f + 0.5) * PitchHopMs * sampleRate / 1000.0);
            var start = centre - n / 2;
            for (var i = 0; i < n; i++)
            {
                var s = start + i;
                var v = s >= 0 && s < mono.Length ? mono[(int)s] : 0f;
                re[i] = float.IsFinite(v) ? v * hann[i] : 0f;
            }

            Array.Clear(im);
            fft.Forward(re, im);
            var energy = 0.0;
            for (var k = 1; k <= n / 2; k++)
            {
                mag[k] = Math.Sqrt(Math.Sqrt(re[k] * re[k] + im[k] * im[k]));
                energy += mag[k];
            }

            midi[f] = -1;
            chroma[f] = new float[12];
            if (energy < MinPitchEnergy) continue;
            Array.Clear(bins);
            for (var k = 1; k <= n / 2; k++)
            {
                var hz = k * binHz;
                if (hz is < ChromaMinHz or > ChromaMaxHz) continue;
                var semitone = DbMath.HzToMidi(hz);
                var below = (int)Math.Floor(semitone);
                var frac = semitone - below;
                bins[(below % 12 + 12) % 12] += mag[k] * (1 - frac);
                bins[(below + 1) % 12] += mag[k] * frac;
            }

            chroma[f] = RecordingAlignmentFeatures.UnitChroma(bins, 1e-6);
            for (var m = MinMidi; m <= MaxMidi; m++)
            {
                var f0 = 440.0 * Math.Pow(2, (m - 69) / 12.0);
                var score = 0.0;
                for (var h = 1; h <= Harmonics; h++)
                {
                    var bin = h * f0 / binHz;
                    var lo = (int)Math.Floor(bin);
                    if (lo + 1 > n / 2) break;
                    var frac = bin - lo;
                    score += (mag[Math.Max(1, lo)] * (1 - frac) + mag[lo + 1] * frac) / Math.Sqrt(h);
                }

                scores[m - MinMidi] = score;
            }

            var best = 0;
            for (var i = 1; i < scores.Length; i++)
            {
                if (scores[i] > scores[best]) best = i;
            }

            var sorted = scores.Order().ToArray();
            var median = sorted[sorted.Length / 2];
            if (scores[best] <= 0) continue;
            midi[f] = best + MinMidi;
            confidence[f] = (float)Math.Clamp((scores[best] - median) / scores[best], 0, 1);
        }

        return (chroma, midi, confidence);
    }
}
