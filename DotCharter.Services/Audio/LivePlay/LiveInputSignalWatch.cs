// LiveInputSignalWatch: the Live Play worker's two input warnings - a dead input (pure digital silence) and a starved reader (the capture ring skipped samples).

using System.Diagnostics;

namespace DotCharter.Services.Audio.LivePlay;

/// <summary>
///     Watches the captured input on the detection worker for the two problems a
///     player cannot hear: an input that delivers nothing but exact zeros, and a
///     reader that falls so far behind the audio thread that the capture ring skips.
///     WORKER-CONFINED: every call comes from the worker tick, or from the UI thread
///     while the worker is joined. Each check returns the new flag value only when
///     it CHANGED (null otherwise), so the caller publishes flips, not levels.
/// </summary>
public sealed class LiveInputSignalWatch(IAppLogger logger)
{
    /// <summary>~4 s of exact zeros at 48 kHz.</summary>
    public const int SilenceWarnSamples = 4 * 48000;

    /// <summary>Consecutive exactly-zero samples, and whether this run ever saw
    /// a non-zero one. PER RUN — <c>StartCore</c> and <c>TearDownAnalysis</c>
    /// both reset them, or the next run starts already most of the way to the
    /// ~4 s warning on the previous run's total.</summary>
    private int _silentSamples;

    private bool _sawAnySignal;

    /// <summary>Worker shadow of the view model's <c>IsInputSilent</c> — the observable
    /// is UI-confined, so the worker tracks its own state and publishes flips.
    /// Reset with the two counters above, and never without also clearing the
    /// observable: a shadow of false under a banner of true can never flip it
    /// back down.</summary>
    private bool _workerInputSilent;

    // Worker-only: when the previous starvation check ran, so the warning can say
    // whether the READER stalled (gap ~ the drop) or the capture stream JUMPED
    // (gap ~ one tick). Zeroed wherever the monitor is (re)created.
    private long _lastStarvationCheckTimestamp;

    /// <summary>The capture-drop accounting for the current analyzer; null while no analyzer exists.</summary>
    public CaptureStreamMonitor? Monitor { get; private set; }

    /// <summary>Consecutive exact-zero samples seen so far this run.</summary>
    public int SilentSamples => _silentSamples;

    /// <summary>Whether this run ever saw a non-zero sample.</summary>
    public bool SawAnySignal => _sawAnySignal;

    /// <summary>The worker's shadow of the dead-input banner.</summary>
    public bool IsSilent => _workerInputSilent;

    /// <summary>Starts drop accounting for a fresh analyzer at <paramref name="sampleRate" />.</summary>
    public void AttachMonitor(int sampleRate)
    {
        Monitor = new CaptureStreamMonitor(sampleRate);
        _lastStarvationCheckTimestamp = 0;
    }

    /// <summary>Drops the drop accounting with the analyzer.</summary>
    public void DetachMonitor() => Monitor = null;

    /// <summary>Forgets the silence counter, the ever-saw-signal memory and the shadow.
    /// The caller clears the banner in the same breath.</summary>
    public void ResetSilence()
    {
        _workerInputSilent = false;
        _silentSamples = 0;
        _sawAnySignal = false;
    }

    /// <summary>Feeds one read of captured samples. Returns the new dead-input flag
    /// when it flips, else null. Only warns during an active session: idle
    /// silence is normal.</summary>
    public bool? TrackSilence(ReadOnlySpan<float> samples, bool sessionActive)
    {
        foreach (var s in samples)
        {
            if (s != 0f)
            {
                _silentSamples = 0;
                _sawAnySignal = true;
                if (!_workerInputSilent) return null;
                _workerInputSilent = false;
                return false;
            }
        }

        _silentSamples += samples.Length;
        if (_silentSamples < SilenceWarnSamples || _workerInputSilent || !sessionActive) return null;
        _workerInputSilent = true;
        logger.Warning(AppLogCategory.Audio,
            "Live Play input is pure digital silence — likely another app instance holds the audio " +
            $"input, or the wrong input channel is selected (everSawSignal={_sawAnySignal}).");
        return true;
    }

    /// <summary>Closes the capture-drop accounting for this tick. Returns the new
    /// starved flag when it flips, else null, logging (Audio) only on the rising
    /// edge so a sustained stall doesn't spam. Gated on an active session so
    /// idle free-play never trips the warning.</summary>
    public bool? EndTick(bool sessionActive)
    {
        var monitor = Monitor;
        if (monitor == null) return null;

        var droppedThisTick = monitor.TickDroppedSamples;
        var now = Stopwatch.GetTimestamp();
        var gapMs = _lastStarvationCheckTimestamp == 0
            ? 0.0
            : Stopwatch.GetElapsedTime(_lastStarvationCheckTimestamp, now).TotalMilliseconds;
        _lastStarvationCheckTimestamp = now;
        if (!monitor.EndTick(sessionActive)) return null;

        if (monitor.IsStarved)
        {
            logger.Warning(AppLogCategory.Audio,
                "Live Play input capture is starved: the detection reader fell behind the audio thread " +
                $"and the ring skipped ~{droppedThisTick} samples (~{monitor.SamplesToMs(droppedThisTick):0} ms) " +
                $"this tick (total dropped {monitor.TotalDroppedSamples}); the previous tick ran {gapMs:0} ms " +
                "earlier. A gap near the drop means this reader was BLOCKED (stem stretching, a " +
                "stem-separation job, or a native call waiting on the engine); a gap near one tick means " +
                "the capture stream JUMPED (an engine restart), not that audio was lost to load. " +
                "Notes will be missed until it recovers.");
        }

        return monitor.IsStarved;
    }
}
