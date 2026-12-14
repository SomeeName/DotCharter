namespace DotCharter.Tone.Audio;

/// <summary>
/// One watchdog-interval snapshot of the audio device world, fed into
/// <see cref="AudioDeviceRecoveryStateMachine.Tick"/>. Built by the playback
/// service from the live JUCE enumeration + engine liveness; kept as plain
/// booleans so the state machine stays hardware-free and unit-testable.
/// </summary>
/// <param name="DesiredDevicePresent">The configured output device name shows
/// up in the current enumeration for the configured driver. Note: ASIO names
/// come from the registry and typically persist while the hardware is
/// unplugged, so for ASIO this is usually <c>true</c>.</param>
/// <param name="EngineAlive">The engine exists and still reports an open
/// device (native <c>getCurrentAudioDevice() != null</c>).</param>
/// <param name="EngineOnDesiredDevice">The running engine is actually bound
/// to the configured driver + device (false while running on a fallback).</param>
/// <param name="TopologyChanged">The output-device enumeration differs from
/// the previous probe — a hot-plug event proxy. Arms retries so a
/// permanently-missing device can't cause periodic engine-restart glitches.</param>
public readonly record struct AudioDeviceProbe(
    bool DesiredDevicePresent,
    bool EngineAlive,
    bool EngineOnDesiredDevice,
    bool TopologyChanged)
{
    /// <summary>The device list gained at least one entry since the previous
    /// scan: something was plugged in. An unplugged ASIO interface keeps its
    /// name in the list, so its own WASAPI endpoints coming back is the only
    /// sign of the replug.</summary>
    public bool DeviceAdded { get; init; }
}

public enum AudioDeviceRecoveryState
{
    /// <summary>Engine healthy (or parked on a fallback with no sign of the desired device).</summary>
    Healthy,
    /// <summary>Device loss detected; waiting for the configured device to come back.</summary>
    DeviceMissing,
    /// <summary>Device reappeared; requiring consecutive sightings before restarting (debounce).</summary>
    ReappearDebounce,
    /// <summary>A recovery attempt was handed to the caller and has not been resolved yet.</summary>
    RecoveryPending,
    /// <summary>Last recovery attempt failed; backing off before considering another one.</summary>
    Cooldown,
}

public enum AudioDeviceRecoveryAction
{
    None,
    /// <summary>Device loss just detected — log, stop playback, raise DeviceLost.</summary>
    ReportLost,
    /// <summary>Device is stably back — restart the engine with the saved configuration.
    /// The caller must resolve the attempt via NotifyRecoverySucceeded/Failed.</summary>
    AttemptRecovery,
}

/// <summary>
/// Pure state machine behind the audio-device disconnect/reconnect watchdog
/// (missing → waiting → reappeared, with debounce and failure backoff).
/// Owns no timers and touches no hardware: the playback service probes the
/// world every few seconds and feeds the result into <see cref="Tick"/>.
///
/// Key behaviors:
///  - A fresh loss arms one immediate recovery attempt.
///  - The device coming back starts the attempt on that same probe (the
///    default debounce is one probe, so no settle wait). If that attempt fails
///    because the driver was not ready yet, one quick retry follows two probes
///    later before the normal back-off applies.
///  - Repeated unplug/replug cannot stack restarts: the machine parks in
///    RecoveryPending until the caller reports the outcome.
///  - A topology change during the back-off after a failed attempt (the
///    interface coming back) starts the next attempt without waiting the
///    back-off out.
///  - After a FAILED attempt, further attempts are gated on a topology
///    change (some hardware — notably ASIO registry entries — never leaves
///    the enumeration, so presence alone must not retrigger restarts) —
///    unless the engine is DEAD: with no audio at all a restart cannot
///    glitch anything, and an ASIO interface replugged without any
///    enumeration change would otherwise never come back, so a dead
///    engine re-arms one attempt every <c>deadRetryTicks</c> probes.
/// </summary>
public sealed class AudioDeviceRecoveryStateMachine
{
    private readonly int _debounceTicks;
    private readonly int _cooldownTicks;
    private readonly int _deadRetryTicks;
    private readonly int _maxFailedAttempts;
    // Failed attempts since the loss; a success or a manual retry clears it.
    private int _failedAttempts;
    // The user asked for another attempt; the next probe starts it.
    private bool _retryRequested;

    private int _debounce;
    private int _cooldown;
    // Consecutive dead-engine probes while missing or cooling down.
    private int _deadTicks;
    // True when the machine is allowed to launch the next recovery attempt.
    // Set on a fresh loss and on every topology change; cleared when an
    // attempt starts so a failed attempt can't loop without new evidence.
    private bool _armed;
    // Whether the previous probe saw the configured device in the list.
    private bool _lastPresent = true;
    // A probe saw the device come back since the last attempt started.
    private bool _sightingSinceAttempt;
    // The attempt now running was started by the device coming back.
    private bool _attemptFromSighting;
    // The one quick retry after a failed "it is back" attempt was used up.
    private bool _quickRetryUsed;

    public AudioDeviceRecoveryState State { get; private set; } = AudioDeviceRecoveryState.Healthy;

    /// <summary>
    /// True once <c>maxFailedAttempts</c> attempts in a row failed. The
    /// timed retries on a dead engine then stop, and the app asks the user to
    /// replug the interface. A replug (a device-list change) and
    /// <see cref="RequestRetry"/> still start an attempt; a success clears it.
    /// </summary>
    public bool GaveUp { get; private set; }

    /// <summary>
    /// True when the last <see cref="Tick"/> was the first probe to see the lost
    /// (or not yet used) configured device again: it reappeared in the list, or
    /// a new device showed up while its name never left the list (ASIO). The
    /// service logs this moment so the gap from replug to rebuild can be read
    /// off the log.
    /// </summary>
    public bool SawDeviceReturn { get; private set; }

    /// <param name="debounceTicks">Consecutive "device present" probes required
    /// before a recovery attempt is issued (≥ 1).</param>
    /// <param name="cooldownTicks">Probes to skip after a failed recovery
    /// attempt before the machine returns to watching (≥ 1).</param>
    /// <param name="deadRetryTicks">Consecutive dead-engine probes after which a
    /// missing device re-arms a recovery attempt without a topology change (≥ 1).</param>
    /// <param name="maxFailedAttempts">Failed attempts in a row after which the
    /// timed retries stop and <see cref="GaveUp"/> turns true (≥ 1).</param>
    public AudioDeviceRecoveryStateMachine(
        int debounceTicks = 1, int cooldownTicks = 5, int deadRetryTicks = 10, int maxFailedAttempts = int.MaxValue)
    {
        _debounceTicks = Math.Max(1, debounceTicks);
        _cooldownTicks = Math.Max(1, cooldownTicks);
        _deadRetryTicks = Math.Max(1, deadRetryTicks);
        _maxFailedAttempts = Math.Max(1, maxFailedAttempts);
    }

    /// <summary>
    /// The user pressed Retry. While the device is lost, the next probe starts
    /// an attempt at once, with no settle wait or back-off, and the failure count
    /// starts over. Ignored while healthy or while an attempt runs.
    /// </summary>
    public void RequestRetry()
    {
        if (State is AudioDeviceRecoveryState.Healthy or AudioDeviceRecoveryState.RecoveryPending) return;
        _retryRequested = true;
    }

    public AudioDeviceRecoveryAction Tick(AudioDeviceProbe probe)
    {
        var returned = probe.DesiredDevicePresent && (!_lastPresent || probe.DeviceAdded);
        _lastPresent = probe.DesiredDevicePresent;
        SawDeviceReturn = returned
            && (State != AudioDeviceRecoveryState.Healthy || (probe.EngineAlive && !probe.EngineOnDesiredDevice));
        if (SawDeviceReturn) _sightingSinceAttempt = true;
        if (_retryRequested && State != AudioDeviceRecoveryState.RecoveryPending)
        {
            _retryRequested = false;
            if (State != AudioDeviceRecoveryState.Healthy)
            {
                _failedAttempts = 0;
                GaveUp = false;
                return StartAttempt();
            }
        }
        return TickState(probe);
    }

    private AudioDeviceRecoveryAction TickState(AudioDeviceProbe probe)
    {
        switch (State)
        {
            case AudioDeviceRecoveryState.Healthy:
                if (!probe.EngineAlive
                    || (probe.EngineOnDesiredDevice && !probe.DesiredDevicePresent))
                {
                    // Engine died (device closed under it) or the configured
                    // device vanished from the enumeration.
                    State = AudioDeviceRecoveryState.DeviceMissing;
                    _armed = true;
                    _debounce = 0;
                    _quickRetryUsed = false;
                    _sightingSinceAttempt = false;
                    _failedAttempts = 0;
                    GaveUp = false;
                    return AudioDeviceRecoveryAction.ReportLost;
                }
                if (!probe.EngineOnDesiredDevice
                    && probe.DesiredDevicePresent
                    && probe.TopologyChanged)
                {
                    // Running on a fallback device and the configured one just
                    // (re)appeared — head for recovery via the usual debounce.
                    State = AudioDeviceRecoveryState.ReappearDebounce;
                    _armed = true;
                    _debounce = 1;
                    if (_debounce >= _debounceTicks) return StartAttempt();
                }
                return AudioDeviceRecoveryAction.None;

            case AudioDeviceRecoveryState.DeviceMissing:
                if (probe.TopologyChanged) _armed = true;
                CountDeadProbe(probe);
                if (probe.DesiredDevicePresent && _armed)
                {
                    State = AudioDeviceRecoveryState.ReappearDebounce;
                    _debounce = 1;
                    if (_debounce >= _debounceTicks) return StartAttempt();
                }
                return AudioDeviceRecoveryAction.None;

            case AudioDeviceRecoveryState.ReappearDebounce:
                if (probe.TopologyChanged) _armed = true;
                if (!probe.DesiredDevicePresent)
                {
                    // Flapped away again — start over.
                    State = AudioDeviceRecoveryState.DeviceMissing;
                    _debounce = 0;
                    return AudioDeviceRecoveryAction.None;
                }
                _debounce++;
                if (_debounce >= _debounceTicks) return StartAttempt();
                return AudioDeviceRecoveryAction.None;

            case AudioDeviceRecoveryState.RecoveryPending:
                // The caller is (or should be) mid-restart; don't issue
                // anything until it reports back. Keep accumulating evidence.
                if (probe.TopologyChanged) _armed = true;
                return AudioDeviceRecoveryAction.None;

            case AudioDeviceRecoveryState.Cooldown:
                return TickCooldown(probe);

            default:
                return AudioDeviceRecoveryAction.None;
        }
    }

    /// <summary>The recovery attempt issued by <see cref="Tick"/> landed on the configured device.</summary>
    public void NotifyRecoverySucceeded()
    {
        if (State != AudioDeviceRecoveryState.RecoveryPending) return;
        State = AudioDeviceRecoveryState.Healthy;
        _debounce = 0;
        _cooldown = 0;
        _deadTicks = 0;
        _armed = false;
        _quickRetryUsed = false;
        _sightingSinceAttempt = false;
        _failedAttempts = 0;
        GaveUp = false;
    }

    /// <summary>
    /// The recovery attempt failed (engine could not be restarted on the
    /// configured device). Back off; a new attempt requires the cooldown to
    /// elapse AND a subsequent topology change (fresh hot-plug evidence).
    /// Returns true when this failure is the one that made <see cref="GaveUp"/> true.
    /// </summary>
    public bool NotifyRecoveryFailed()
    {
        if (State != AudioDeviceRecoveryState.RecoveryPending) return false;
        State = AudioDeviceRecoveryState.Cooldown;
        var gaveUpBefore = GaveUp;
        if (++_failedAttempts >= _maxFailedAttempts) GaveUp = true;
        // The attempt started on the very first probe that saw the device back,
        // with no settle wait. If the driver was not ready yet, try once more
        // two probes later instead of backing off for the full time.
        if (_attemptFromSighting && !_quickRetryUsed)
        {
            _quickRetryUsed = true;
            _armed = true;
        }
        // A topology change seen while the attempt ran (the interface was
        // replugged during it) is the evidence the back-off waits for, so the
        // back-off shrinks to a single probe instead of losing that replug.
        _cooldown = _armed ? 1 : _cooldownTicks;
        _debounce = 0;
        return GaveUp && !gaveUpBefore;
    }

    /// <summary>
    /// The user applied a configuration manually (settings dialog / startup).
    /// Whatever the watchdog thought it knew is stale — start fresh.
    /// </summary>
    public void Reset()
    {
        State = AudioDeviceRecoveryState.Healthy;
        _debounce = 0;
        _cooldown = 0;
        _deadTicks = 0;
        _armed = false;
        _quickRetryUsed = false;
        _sightingSinceAttempt = false;
        _failedAttempts = 0;
        _retryRequested = false;
        GaveUp = false;
    }

    private AudioDeviceRecoveryAction TickCooldown(AudioDeviceProbe probe)
    {
        if (probe.TopologyChanged && probe.DesiredDevicePresent)
        {
            // Fresh hot-plug evidence (the interface's endpoints came back)
            // ends the back-off at once, so a replugged interface is not left
            // silent until the back-off runs out.
            State = AudioDeviceRecoveryState.ReappearDebounce;
            _armed = true;
            _debounce = 1;
            return _debounce >= _debounceTicks ? StartAttempt() : AudioDeviceRecoveryAction.None;
        }
        if (probe.TopologyChanged) _armed = true;
        CountDeadProbe(probe);
        if (--_cooldown <= 0)
            State = AudioDeviceRecoveryState.DeviceMissing;
        return AudioDeviceRecoveryAction.None;
    }

    private void CountDeadProbe(AudioDeviceProbe probe)
    {
        if (probe.EngineAlive)
        {
            _deadTicks = 0;
            return;
        }
        if (++_deadTicks < _deadRetryTicks) return;
        _deadTicks = 0;
        // After too many failures only a replug or the user's Retry starts the next one.
        if (!GaveUp) _armed = true;
    }

    private AudioDeviceRecoveryAction StartAttempt()
    {
        State = AudioDeviceRecoveryState.RecoveryPending;
        _attemptFromSighting = _sightingSinceAttempt;
        _sightingSinceAttempt = false;
        _armed = false;
        _debounce = 0;
        _deadTicks = 0;
        return AudioDeviceRecoveryAction.AttemptRecovery;
    }
}
