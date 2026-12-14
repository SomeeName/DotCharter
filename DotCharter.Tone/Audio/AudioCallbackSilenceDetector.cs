namespace DotCharter.Tone.Audio;

/// <summary>
/// Notices an open device whose audio callback stopped running.
/// <para>
/// Under heavy system load an ASIO USB interface once got stuck after a burst
/// of under-runs: the device stayed open and Windows still showed it as fine,
/// but its stream stopped and every app on it went silent. JUCE only reopens
/// the device when the driver asks for a reset, and this driver never asked.
/// <see cref="AudioDeviceClosedDetector"/> does not see it either, because the
/// sample rate never drops to 0. So this watches the render clock itself: once
/// it has been running, <see cref="StoppedMs"/> without a new block while the
/// device is still open counts as stopped.
/// </para>
/// <para>
/// A closed device (sample rate 0) is the closed detector's case, so it resets
/// this one, and the clock has to run again before this watches it. Pure (the
/// time is passed in), so it is tested without a device.
/// </para>
/// </summary>
internal sealed class AudioCallbackSilenceDetector
{
    /// <summary>How long an open device may go without a callback before it counts as stopped.</summary>
    internal const long StoppedMs = 500;

    private object? _engine;
    private long? _lastFrames;
    private long _lastMoveMs;
    private bool _running;
    private bool _reported;

    /// <summary>
    /// Feeds one poll. Returns true exactly once per stop, when the clock was
    /// running and then did not move for <see cref="StoppedMs"/> while the
    /// device stayed open. A new engine instance starts fresh.
    /// </summary>
    internal bool Observe(object? engine, int sampleRate, bool clockValid, long renderFrames, long nowMs)
    {
        if (!ReferenceEquals(engine, _engine))
        {
            _engine = engine;
            Forget();
        }
        if (engine is null || sampleRate <= 0)
        {
            Forget();
            return false;
        }

        if (clockValid && renderFrames != _lastFrames)
        {
            // A reading after an earlier one proves the callback runs.
            _running = _lastFrames is not null;
            _lastFrames = renderFrames;
            _lastMoveMs = nowMs;
            _reported = false;
            return false;
        }

        if (!_running || _reported || nowMs - _lastMoveMs < StoppedMs) return false;
        _reported = true;
        return true;
    }

    private void Forget()
    {
        _lastFrames = null;
        _running = false;
        _reported = false;
    }
}

/// <summary>Why the health monitor reported the device as silent.</summary>
internal enum AudioDeviceSilence
{
    /// <summary>The engine closed its device and no callback followed.</summary>
    Closed,
    /// <summary>The device stayed open but its callback stopped running.</summary>
    CallbackStopped,
}
