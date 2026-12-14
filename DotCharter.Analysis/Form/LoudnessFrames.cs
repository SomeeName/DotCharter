namespace DotCharter.Analysis.Form;

/// <summary>
///     A stem's loudness as the mean square of its samples per short frame (full scale = 1), small enough to keep
///     between calls, and the loudness of any stretch of it in dB. Pure arithmetic over samples already decoded.
/// </summary>
public sealed class LoudnessFrames
{
    /// <summary>The frame length in milliseconds.</summary>
    public const double FrameMs = 50;

    private readonly float[] _meanSquares;

    private LoudnessFrames(float[] meanSquares) => _meanSquares = meanSquares;

    /// <summary>How many frames the stem has.</summary>
    public int Count => _meanSquares.Length;

    /// <summary>Frames from interleaved 16-bit samples with <paramref name="channels" /> channels at <paramref name="sampleRate" />.</summary>
    public static LoudnessFrames FromPcm(short[] samples, int channels, int sampleRate)
    {
        ArgumentNullException.ThrowIfNull(samples);
        channels = Math.Max(1, channels);
        var perFrame = Math.Max(1, (int)Math.Round(sampleRate * FrameMs / 1000.0)) * channels;
        var frames = new float[(samples.Length + perFrame - 1) / perFrame];
        for (var f = 0; f < frames.Length; f++)
        {
            var start = f * perFrame;
            var end = Math.Min(samples.Length, start + perFrame);
            var sum = 0.0;
            for (var i = start; i < end; i++)
            {
                var s = samples[i] / 32768.0;
                sum += s * s;
            }

            frames[f] = (float)(sum / Math.Max(1, end - start));
        }

        return new LoudnessFrames(frames);
    }

    /// <summary>How far (dB) a frame must rise over the quieter of the two before it to count as an onset.</summary>
    public const double OnsetRiseDb = 9;

    /// <summary>The quietest a frame may be (dB) and still be an onset, so noise in a near-silent stem is not one.</summary>
    public const double OnsetFloorDb = -45;

    /// <summary>
    ///     How many onsets start from <paramref name="fromMs" /> up to <paramref name="toMs" />: frames at least
    ///     <see cref="OnsetFloorDb" /> loud that rise <see cref="OnsetRiseDb" /> over the quieter of the two frames before,
    ///     and whose previous frame was no onset. A rough count, as fine as the 50 ms frames: hits closer together merge.
    /// </summary>
    public int Onsets(double fromMs, double toMs)
    {
        var first = Math.Max(0, (int)Math.Floor(fromMs / FrameMs));
        var last = Math.Min(_meanSquares.Length, (int)Math.Floor(toMs / FrameMs));
        var count = 0;
        for (var f = first; f < last; f++)
        {
            if (IsOnset(f)) count++;
        }

        return count;
    }

    private bool IsOnset(int f)
    {
        if (f > 0 && IsRise(f - 1)) return false;
        return IsRise(f);
    }

    private bool IsRise(int f)
    {
        var db = SongFormAnalyzer.Db(_meanSquares[f]);
        if (db < OnsetFloorDb) return false;
        var before = f == 0 ? SongFormAnalyzer.SilenceDb
            : SongFormAnalyzer.Db(Math.Min(_meanSquares[f - 1], f > 1 ? _meanSquares[f - 2] : _meanSquares[f - 1]));
        return db - before >= OnsetRiseDb;
    }

    /// <summary>The loudness in dB of the frames from <paramref name="fromMs" /> up to <paramref name="toMs" />; silence past the end.</summary>
    public double Db(double fromMs, double toMs)
    {
        var first = Math.Max(0, (int)Math.Floor(fromMs / FrameMs));
        var last = Math.Min(_meanSquares.Length, Math.Max(first + 1, (int)Math.Ceiling(toMs / FrameMs)));
        if (first >= last) return SongFormAnalyzer.SilenceDb;
        var sum = 0.0;
        for (var f = first; f < last; f++) sum += _meanSquares[f];
        return SongFormAnalyzer.Db(sum / (last - first));
    }
}
