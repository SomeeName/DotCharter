namespace DotCharter.Tone.Audio.Diagnostics;

/// <summary>
///     Pure detector for audio-callback stalls (buffer under-runs / "xruns") — the
///     usual cause of audible dropouts, clicks and stutter. It needs NO native ABI
///     change: it watches the engine's render clock — the {frames rendered, QPC
///     tick of that block} pair the device callback publishes — against a managed
///     QPC "now". The time since the callback last published a block is the
///     STALENESS. A healthy callback publishes every block period, so a staleness
///     of several block periods means the audio thread missed its deadline and the
///     device under-ran.
///     <para>
///     This is a HEURISTIC, not a sample-accurate xrun counter (that would be an
///     atomic counter inside the native callback plus one ABI getter). It reliably
///     catches stalls that overlap a poll — i.e. the sustained or repeated
///     dropouts a user actually hears and asks about — and cannot see a single
///     sub-poll micro-glitch. Kept pure so <see cref="Observe" /> is unit-tested
///     with injected clock values.
///     </para>
/// </summary>
public sealed class AudioDropoutDetector
{
    /// <summary>A stall is flagged once the callback has not published for this
    /// many block periods…</summary>
    public const double GapBlockPeriods = 3.0;

    /// <summary>…but never below this floor, so a tiny buffer (sub-millisecond
    /// block period) does not false-positive on ordinary OS scheduler jitter.</summary>
    public const double GapFloorMs = 12.0;

    private bool _inGap;

    // What was running while the current gap lasted. A dropout is reported
    // against these, not against whatever the poll that ended it read: by then
    // the device may be gone and report 0 Hz / 0 frames.
    private int _gapSampleRate;
    private int _gapBlockFrames;
    private double _gapWorstStalenessMs;

    /// <summary>A finished dropout: how long the audio thread stalled at worst, and
    /// the device config that was running while it did.</summary>
    public readonly record struct Dropout(
        double WorstStalenessMs,
        int SampleRate,
        int BlockFrames,
        double BlockPeriodMs);

    /// <summary>Outcome of one poll. <see cref="GapStarted" /> is the edge where a
    /// stall begins; <see cref="Dropout" /> is set only on the poll where a stall
    /// ends with the callback running again, which is the one case that is a real
    /// dropout. A gap cut short because the device closed or its config changed
    /// (an engine rebuild) is dropped and reports no dropout.
    /// <see cref="StalenessMs" /> is how long since the audio callback last
    /// published a block.</summary>
    public readonly record struct Poll(
        bool GapStarted,
        bool InGap,
        double StalenessMs,
        double ThresholdMs,
        double BlockPeriodMs,
        Dropout? Dropout);

    /// <summary>
    ///     Feed one observation. <paramref name="hostTicks" /> is the QPC tick the
    ///     render clock published; <paramref name="nowTicks" /> is a managed QPC
    ///     reading (<c>Stopwatch.GetTimestamp()</c>) and
    ///     <paramref name="ticksPerSecond" /> its frequency
    ///     (<c>Stopwatch.Frequency</c>) — on Windows both are the same QPC, so the
    ///     difference is a real elapsed time. An invalid clock (device closed /
    ///     between devices) drops any active gap and reports nothing: the callback
    ///     stopped because the device went away, not because it fell behind.
    /// </summary>
    public Poll Observe(bool clockValid, long hostTicks, long nowTicks, long ticksPerSecond,
        int sampleRate, int blockFrames)
    {
        if (!clockValid || ticksPerSecond <= 0 || sampleRate <= 0 || blockFrames <= 0)
        {
            Reset();
            return new Poll(false, false, 0, 0, 0, null);
        }

        // The device came back with a different config while we were in a gap:
        // that was a device restart or engine rebuild, not a stall.
        if (_inGap && (sampleRate != _gapSampleRate || blockFrames != _gapBlockFrames)) Reset();

        var blockPeriodMs = blockFrames * 1000.0 / sampleRate;
        var thresholdMs = Math.Max(GapFloorMs, blockPeriodMs * GapBlockPeriods);
        var stalenessMs = (nowTicks - hostTicks) * 1000.0 / ticksPerSecond;
        if (stalenessMs < 0) stalenessMs = 0; // guard a tiny clock skew

        var stalling = stalenessMs > thresholdMs;
        var started = stalling && !_inGap;
        Dropout? dropout = null;
        if (started)
        {
            _gapSampleRate = sampleRate;
            _gapBlockFrames = blockFrames;
            _gapWorstStalenessMs = stalenessMs;
        }
        else if (stalling)
        {
            _gapWorstStalenessMs = Math.Max(_gapWorstStalenessMs, stalenessMs);
        }
        else if (_inGap)
        {
            dropout = new Dropout(_gapWorstStalenessMs, _gapSampleRate, _gapBlockFrames,
                _gapBlockFrames * 1000.0 / _gapSampleRate);
        }

        _inGap = stalling;
        return new Poll(started, _inGap, stalenessMs, thresholdMs, blockPeriodMs, dropout);
    }

    /// <summary>The warning line for one dropout.</summary>
    public static string Describe(Dropout dropout) =>
        $"Audio dropout: the audio callback stalled ~{dropout.WorstStalenessMs:F1} ms " +
        $"(block period {dropout.BlockPeriodMs:F2} ms at {dropout.SampleRate} Hz / {dropout.BlockFrames} frames). " +
        "Likely a buffer under-run — raise the buffer size or reduce CPU/DSP load if this repeats.";

    /// <summary>Forget any in-progress gap without reporting it (call when the
    /// device is (re)opened, the engine changes, or logging is off).</summary>
    public void Reset()
    {
        _inGap = false;
        _gapSampleRate = 0;
        _gapBlockFrames = 0;
        _gapWorstStalenessMs = 0;
    }
}
