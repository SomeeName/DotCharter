using DotCharter.Core.Signal;
using JuceSharp.Dsp;

namespace DotCharter.Analysis.Features;

/// <summary>
///     How a <see cref="StemPitchTrack" /> is read: a frame every <see cref="HopMs" />, each over the <see cref="WindowMs" />
///     that starts there (rounded up to a power of two in samples), and the notes from <see cref="MinMidi" /> to
///     <see cref="MaxMidi" />. Part of the cache key, so two reads with other options are two tracks.
/// </summary>
public sealed record StemPitchTrackOptions(double HopMs = 10, double WindowMs = 170, int MinMidi = 21, int MaxMidi = 112)
{
    /// <summary>The options every stem check uses unless it needs others.</summary>
    public static StemPitchTrackOptions Default { get; } = new();

    /// <summary>Throws when the options cannot make a track.</summary>
    public void Validate()
    {
        if (HopMs is < 1 or > 1000) throw new ArgumentOutOfRangeException(nameof(HopMs), "hopMs must be 1 to 1000");
        if (WindowMs is < 20 or > 1000) throw new ArgumentOutOfRangeException(nameof(WindowMs), "windowMs must be 20 to 1000");
        if (MinMidi < 0 || MaxMidi > 127 || MaxMidi <= MinMidi) throw new ArgumentOutOfRangeException(nameof(MinMidi), "need 0 <= minMidi < maxMidi <= 127");
    }
}

/// <summary>
///     A stem's pitch track: for every frame, how strong each semitone (<see cref="StemPitchTrackOptions.MinMidi" /> to
///     <see cref="StemPitchTrackOptions.MaxMidi" />) is in the spectrum of the window that starts there, and the strongest
///     peak of that window. A frame's window starts at its time, so a read a few tens of ms after an attack hears the
///     note and not the one before it. Each semitone's level is the strongest spectrum value within half a semitone of
///     it, or the value at its own frequency where the bins are wider than that (the lowest bass notes). The FFT is
///     zero-padded to twice the window, so neighbouring low notes still fall on different bins. Pure and deterministic;
///     the whole stem is read once and every read after that is a lookup, which is why the stem checks share it.
/// </summary>
public sealed class StemPitchTrack
{
    private readonly float[][] _levels;
    private readonly float[] _peaks;
    private readonly double _hopMs;

    private StemPitchTrack(StemPitchTrackOptions options, double durationMs, int windowSamples, int sampleRate, float[][] levels, float[] peaks)
    {
        Options = options;
        DurationMs = durationMs;
        WindowMsActual = windowSamples * 1000.0 / sampleRate;
        _hopMs = options.HopMs;
        _levels = levels;
        _peaks = peaks;
        Loudest = peaks.Length == 0 ? 0f : peaks.Max();
    }

    public StemPitchTrackOptions Options { get; }

    /// <summary>How long the stem is.</summary>
    public double DurationMs { get; }

    /// <summary>The window each frame reads, after rounding to a power of two in samples.</summary>
    public double WindowMsActual { get; }

    /// <summary>How many frames there are.</summary>
    public int FrameCount => _peaks.Length;

    /// <summary>The strongest peak of the whole stem, the reference for "silent".</summary>
    public float Loudest { get; }

    /// <summary>Reads <paramref name="mono" /> once into a track.</summary>
    public static StemPitchTrack Analyze(ReadOnlySpan<float> mono, int sampleRate, StemPitchTrackOptions? options = null, CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sampleRate);
        options ??= StemPitchTrackOptions.Default;
        options.Validate();
        var window = (int)Math.Min(1 << 16, NextPowerOfTwo((int)Math.Ceiling(sampleRate * options.WindowMs / 1000.0)));
        var n = 2 * window;
        var durationMs = mono.Length * 1000.0 / sampleRate;
        var frames = Math.Max(0, (int)Math.Ceiling(durationMs / options.HopMs));
        var notes = options.MaxMidi - options.MinMidi + 1;
        var levels = new float[frames][];
        var peaks = new float[frames];

        var binHz = (double)sampleRate / n;
        var nyquistBin = n / 2;
        var (lowBin, highBin, centre) = NoteBins(options, binHz, nyquistBin);
        var peakFrom = Math.Max(1, lowBin[0]);
        var peakTo = Math.Min(nyquistBin, highBin[notes - 1]);

        var fft = new JuceFft(n);
        var hann = new float[window];
        for (var i = 0; i < window; i++) hann[i] = 0.5f - 0.5f * MathF.Cos(2f * MathF.PI * i / (window - 1));
        var re = new float[n];
        var im = new float[n];
        var mag = new float[nyquistBin + 1];
        for (var f = 0; f < frames; f++)
        {
            if ((f & 127) == 0) ct.ThrowIfCancellationRequested();
            var start = (long)Math.Round(f * options.HopMs * sampleRate / 1000.0);
            Array.Clear(re);
            Array.Clear(im);
            for (var i = 0; i < window; i++)
            {
                var s = start + i;
                if (s >= mono.Length) break;
                var v = mono[(int)s];
                re[i] = float.IsFinite(v) ? v * hann[i] : 0f;
            }

            fft.Forward(re, im);
            for (var k = 0; k <= nyquistBin; k++) mag[k] = MathF.Sqrt(re[k] * re[k] + im[k] * im[k]);

            var peak = 0f;
            for (var k = peakFrom; k <= peakTo; k++) peak = Math.Max(peak, mag[k]);
            peaks[f] = peak;
            var row = new float[notes];
            for (var m = 0; m < notes; m++) row[m] = NoteLevel(mag, lowBin[m], highBin[m], centre[m], nyquistBin);
            levels[f] = row;
        }

        return new StemPitchTrack(options, durationMs, window, sampleRate, levels, peaks);
    }

    /// <summary>The frame whose window starts nearest <paramref name="timeMs" />, clamped to the stem; -1 for none.</summary>
    public int FrameAt(double timeMs) => FrameCount == 0 ? -1 : Math.Clamp((int)Math.Round(timeMs / _hopMs), 0, FrameCount - 1);

    /// <summary>The time frame <paramref name="frame" />'s window starts at.</summary>
    public double FrameTimeMs(int frame) => frame * _hopMs;

    /// <summary>The strongest peak of a frame's window (linear magnitude).</summary>
    public float Peak(int frame) => frame >= 0 && frame < FrameCount ? _peaks[frame] : 0f;

    /// <summary>
    ///     How strong <paramref name="midi" /> is in a frame, in dB under the frame's strongest peak (0 = it is the peak);
    ///     null outside the track's notes, <see cref="FloorDb" /> for nothing there.
    /// </summary>
    public double? LevelDb(int frame, int midi)
    {
        if (midi < Options.MinMidi || midi > Options.MaxMidi || frame < 0 || frame >= FrameCount) return null;
        var peak = _peaks[frame];
        var value = _levels[frame][midi - Options.MinMidi];
        return peak <= 0 || value <= 0 ? FloorDb : DbMath.ToDb(value / (double)peak, FloorDb);
    }

    /// <summary>The linear level of <paramref name="midi" /> in a frame; 0 outside the track.</summary>
    public float Level(int frame, int midi) =>
        midi < Options.MinMidi || midi > Options.MaxMidi || frame < 0 || frame >= FrameCount ? 0f : _levels[frame][midi - Options.MinMidi];

    /// <summary>The strongest semitone of a frame, or -1 for a silent one.</summary>
    public int StrongestNote(int frame)
    {
        if (frame < 0 || frame >= FrameCount || _peaks[frame] <= 0) return -1;
        var row = _levels[frame];
        var best = 0;
        for (var i = 1; i < row.Length; i++)
        {
            if (row[i] > row[best]) best = i;
        }

        return row[best] > 0 ? best + Options.MinMidi : -1;
    }

    /// <summary>The lowest level <see cref="LevelDb" /> reports.</summary>
    public const double FloorDb = -120;

    private static float NoteLevel(float[] mag, int lo, int hi, double centre, int nyquistBin)
    {
        var best = 0f;
        for (var k = lo; k <= hi && k <= nyquistBin; k++) best = Math.Max(best, mag[k]);
        var a = (int)Math.Floor(centre);
        if (a < 1 || a + 1 > nyquistBin) return best;
        var frac = (float)(centre - a);
        return Math.Max(best, mag[a] * (1 - frac) + mag[a + 1] * frac);
    }

    // Per note: the first and last bin within half a semitone of it, and its own frequency in bins.
    private static (int[] Low, int[] High, double[] Centre) NoteBins(StemPitchTrackOptions options, double binHz, int nyquistBin)
    {
        var notes = options.MaxMidi - options.MinMidi + 1;
        var low = new int[notes];
        var high = new int[notes];
        var centre = new double[notes];
        for (var m = 0; m < notes; m++)
        {
            var midi = options.MinMidi + m;
            centre[m] = Hz(midi) / binHz;
            low[m] = Math.Clamp((int)Math.Ceiling(Hz(midi - 0.5) / binHz), 1, nyquistBin + 1);
            high[m] = Math.Clamp((int)Math.Floor(Hz(midi + 0.5) / binHz), 0, nyquistBin);
        }

        return (low, high, centre);
    }

    /// <summary>The frequency of a (fractional) MIDI note, A4 = 440 Hz.</summary>
    public static double Hz(double midi) => 440.0 * Math.Pow(2, (midi - 69) / 12.0);

    private static long NextPowerOfTwo(int value)
    {
        long p = 1;
        while (p < value) p <<= 1;
        return p;
    }
}
