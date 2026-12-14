using DotCharter.Tone.Audio.Engine;
using JuceSharp;
using JuceDriver = JuceSharp.AudioDriver;
using Timer = System.Timers.Timer;

namespace DotCharter.Tone.Audio;

/// <summary>
///     What the device watchdog needs from <see cref="JuceAudioPlaybackService" />:
///     the engine and its config, the gates and guards it shares with a settings
///     apply, the sources it pauses on a loss, the two ways back (reopen in place,
///     full rebuild) and the service's three device events.
/// </summary>
internal sealed record AudioDeviceWatchdogLink(
    object Sender,
    Func<bool> IsDisposing,
    Func<DeviceReopenGuard> ReopenGuard,
    Func<JuceAudioEngine?> Engine,
    Func<JuceEngineConfig?> ActiveEngineConfig,
    object EngineConfigGate,
    Action StopTransportClock,
    Func<IEnumerable<JuceAudioSource?>> PlayingSources,
    Action ClearScheduledClicks,
    Action FlushMidiActiveNotes,
    Action<JuceAudioEngine> AfterDeviceChangedInPlace,
    Action<RigConfig> RebuildEngine,
    Func<EventHandler?> DeviceLost,
    Func<EventHandler<AudioDeviceReconnectedEventArgs>?> DeviceReconnected,
    Func<EventHandler?> DeviceRecoveryGaveUp);

/// <summary>
/// Audio-interface disconnect/reconnect auto-recovery. A periodic managed
/// watchdog probes device liveness:
///
///  - Device presence: the configured output device name (matched BY NAME,
///    same fields RigConfig persists) is looked up in the live JUCE
///    enumeration. WASAPI re-scans actual endpoints, so hot-unplug/-replug
///    is reflected. ASIO names come from the registry and usually persist
///    while the hardware is unplugged — for those, recovery is driven by the
///    engine-liveness signal plus enumeration-topology changes (the
///    interface's WASAPI endpoints appearing is the hot-plug proxy).
///  - Engine liveness: native <c>dca_engine_get_sample_rate</c> returns 0
///    when JUCE has no open device (e.g. an ASIO reset that failed
///    after the hardware vanished).
///
/// When loss is detected we pause playback, raise <c>DeviceLost</c>
/// and keep polling; on the first probe that sees the configured device back
/// (<see cref="AudioDeviceRecoveryStateMachine"/>) the engine first reopens its
/// own device in place (<see cref="DeviceRecoveryAttempt"/>), which keeps
/// everything loaded. Only if that fails is it rebuilt via
/// the normal ApplyAudioConfiguration path (forced full replace) — the
/// loaded song, stems, VSTs and mixer state are restored by the existing
/// ReplaceEngine rehydration logic (the stem half of that claim was FALSE
/// until the snapshot/restore in <c>RestoreStemsAfterEngineRebuild</c>: the
/// teardown cleared the stem dictionary and nothing re-issued it) — and
/// <c>DeviceReconnected</c>
/// fires so the UI can refresh. Manual settings-dialog restarts are never
/// fought: ticks are skipped while an apply is in flight, and every manual
/// apply resets the watchdog.
/// <para>
/// <see cref="JuceAudioPlaybackService" /> owns one; it holds no engine state
/// of its own, so an engine rebuild has nothing of it to replay.
/// </para>
/// </summary>
internal sealed class AudioDeviceWatchdog
{
    private const double DeviceWatchdogIntervalMs = 3000;
    // While the device is lost the watchdog checks once a second, so a replug
    // is noticed right away. The rebuild attempts themselves stay rare:
    // the counts below are in these one-second probes, so a failed attempt backs
    // off for 15 s and a dead engine with no hot-plug evidence retries every 30 s.
    private const double LostDeviceWatchdogIntervalMs = 1000;

    private readonly AudioDeviceWatchdogLink _link;
    private readonly IAppLogger? _logger;
    private readonly Timer _watchdogTimer;
    private readonly AudioDeviceRecoveryStateMachine _recovery =
        new(debounceTicks: DeviceReopenGuard.ReplugSettleProbes, cooldownTicks: 15, deadRetryTicks: 30, maxFailedAttempts: 2);
    private readonly AudioDeviceProbeBuilder _probe;

    // Last config handed to ApplyAudioConfiguration — the recovery target.
    private volatile RigConfig? _watchdogConfig;
    // > 0 while ApplyAudioConfiguration runs (manual apply OR watchdog
    // recovery). The probe skips its tick entirely in that window.
    private int _configApplyDepth;
    // Reentrancy guard: System.Timers.Timer fires on the thread pool and a
    // recovery attempt (full engine rebuild) can easily outlast one interval.
    private int _watchdogBusy;
    private volatile bool _deviceLost;
    // When the loss was declared and when a probe first saw the device again
    // (Environment.TickCount64). Only for the log lines that measure recovery.
    private long _deviceLostAtMs;
    private long _deviceSeenAgainAtMs;

    /// <summary>Builds the probe and the timer and starts it. Cheap probe (device
    /// enumeration + a couple of int reads) every few seconds; no-ops
    /// until the first ApplyAudioConfiguration provides a config to watch.</summary>
    internal AudioDeviceWatchdog(AudioDeviceWatchdogLink link, IAppLogger? logger)
    {
        _link = link;
        _logger = logger;
        _probe = new AudioDeviceProbeBuilder(logger, DeviceWatchdogIntervalMs);
        _watchdogTimer = new Timer(DeviceWatchdogIntervalMs) { AutoReset = true };
        _watchdogTimer.Elapsed += (_, _) => WatchdogTick();
        _watchdogTimer.Start();
    }

    internal bool IsDeviceLost => _deviceLost;

    internal bool IsDeviceRecoveryGaveUp => _deviceLost && _recovery.GaveUp;

    /// <summary>The config the last apply handed over, or null before the first one.</summary>
    internal RigConfig? WatchedConfig => _watchdogConfig;

    /// <summary>Stops FUTURE ticks only; <see cref="WaitForWatchdogIdle" /> waits for one in flight.</summary>
    internal void StopTimer()
    {
        _watchdogTimer.Stop();
        _watchdogTimer.Dispose();
    }

    /// <summary>Let the watchdog know a (manual or recovery) restart is in flight
    /// so its probe timer never fights a settings-dialog apply.</summary>
    internal void BeginConfigApply() => Interlocked.Increment(ref _configApplyDepth);

    /// <summary>Ends the apply <see cref="BeginConfigApply" /> started and makes
    /// <paramref name="config" /> the recovery target.</summary>
    internal void EndConfigApply(RigConfig config, bool manualApply)
    {
        _watchdogConfig = config;
        if (manualApply)
        {
            // A manual apply supersedes whatever the watchdog thought it
            // knew (new device, new driver, ...). Start observing fresh.
            _recovery.Reset();
            _deviceLost = false;
            // Re-scan on the very next tick: a manual apply just changed the
            // device world we are watching, so the thinned healthy-tick
            // enumeration must not skip past it.
            _probe.Reset();
        }
        Interlocked.Decrement(ref _configApplyDepth);
    }

    /// <summary>An apply that does not hand over a new target (the in-place rate requests).</summary>
    internal void EndConfigApply() => Interlocked.Decrement(ref _configApplyDepth);

    /// <summary>Bounded wait for an in-flight <see cref="WatchdogTick"/> (see <see cref="DeviceReopenGuard.WaitForIdle"/>).</summary>
    internal bool WaitForWatchdogIdle(TimeSpan budget) => _link.ReopenGuard().WaitForIdle(() => Volatile.Read(ref _watchdogBusy), budget);

    internal void WatchdogTick()
    {
        if (_link.IsDisposing() || _link.ReopenGuard().ReopenAbandoned) return;
        if (Interlocked.CompareExchange(ref _watchdogBusy, 1, 0) != 0) return;
        try
        {
            if (_link.IsDisposing()) return;
            if (Volatile.Read(ref _configApplyDepth) > 0) return;
            var cfg = _watchdogConfig;
            if (cfg == null) return; // nothing applied yet — nothing to watch

            AudioDeviceProbe probe;
            try
            {
                probe = BuildDeviceProbe(cfg);
            }
            catch (ObjectDisposedException)
            {
                // Engine swapped out from under us (manual restart racing the
                // depth check). Skip this tick; the next one sees fresh state.
                return;
            }

            var action = _recovery.Tick(probe);
            if (_recovery.SawDeviceReturn) LogDeviceSeenAgain(cfg);
            switch (action)
            {
                case AudioDeviceRecoveryAction.ReportLost:
                    DeclareDeviceLost(cfg);
                    break;
                case AudioDeviceRecoveryAction.AttemptRecovery:
                    AttemptDeviceRecovery(cfg);
                    break;
            }
        }
        catch (Exception ex)
        {
            _logger?.Warning(AppLogCategory.Audio, "Audio device watchdog tick failed", ex);
        }
        finally
        {
            Interlocked.Exchange(ref _watchdogBusy, 0);
            FollowRecoveryStateWithTheWatchdogInterval();
        }
    }

    /// <summary>How often the watchdog checks the device in each recovery state:
    /// every 3 s while healthy, every second while the device is lost.</summary>
    internal static double WatchdogIntervalFor(AudioDeviceRecoveryState state) =>
        state == AudioDeviceRecoveryState.Healthy ? DeviceWatchdogIntervalMs : LostDeviceWatchdogIntervalMs;

    private void FollowRecoveryStateWithTheWatchdogInterval()
    {
        var wanted = WatchdogIntervalFor(_recovery.State);
        try
        {
            // Setting the interval restarts the timer, so only set it when it changes.
            if (_watchdogTimer.Interval != wanted) _watchdogTimer.Interval = wanted;
        }
        catch (ObjectDisposedException)
        {
            // Dispose stopped the timer while this tick ran; there is nothing left to pace.
        }
    }

    /// <summary>
    /// Called by the health monitor's thread when <paramref name="engine"/>'s
    /// device closed and stayed silent, or stayed open while its callback stopped.
    /// Marks that engine dead and checks the device at once on the thread pool,
    /// instead of after the stall heartbeat. Ignored for an engine that is not the current one, and while a
    /// settings apply or rebuild is running (those close the device on purpose).
    /// When a check is already running, the mark stays and the next one sees it.
    /// </summary>
    internal void OnEngineReportedDeviceClosed(JuceAudioEngine engine, AudioDeviceSilence why)
    {
        if (_link.IsDisposing() || !ReferenceEquals(engine, _link.Engine())) return;
        if (Volatile.Read(ref _configApplyDepth) > 0) return;
        _probe.MarkDeviceClosed(engine);
        DeviceRecoveryLog.Silent(_logger, why);
        ThreadPool.UnsafeQueueUserWorkItem(static watchdog => watchdog.WatchdogTick(), this, preferLocal: false);
    }

    private static (string BareName, JuceDriver Driver) DesiredOutputDevice(RigConfig cfg)
    {
        var driver = cfg.AudioDriver.Equals("ASIO", StringComparison.OrdinalIgnoreCase)
            ? JuceDriver.Asio
            : JuceDriver.Wasapi;
        var name = EngineConfigPolicy.ResolveOutputDeviceId(cfg, driver);
        if (driver == JuceDriver.Wasapi)
            (name, _) = WasapiDeviceLabels.ParseWasapiLabel(name);
        return (name ?? string.Empty, driver);
    }

    private AudioDeviceProbe BuildDeviceProbe(RigConfig cfg)
    {
        var (desired, driver) = DesiredOutputDevice(cfg);
        return _probe.Build(_link.Engine(), _link.ActiveEngineConfig(), desired, driver, _recovery.State);
    }

    /// <summary>Budget for a rebuilt engine's first callbacks before a recovery counts as failed.</summary>
    private const int RecoveryCallbackBudgetMs = 2000;

    private bool NewEngineCallsBack()
    {
        var engine = _link.Engine();
        if (engine == null) return false;
        return AudioCallbackStallDetector.WaitForCallbackProgress(
            () => (engine.TryGetRenderClock(out var frames, out _), frames),
            () => Environment.TickCount64,
            Thread.Sleep,
            RecoveryCallbackBudgetMs,
            pollMs: 20);
    }

    /// <summary>
    /// The device is gone: stop the transport clock, tell the UI, then pause the
    /// native sources. The managed transport stops FIRST because pausing a
    /// source whose device has stopped calling back waits for a callback that never
    /// comes (JUCE's transport stop polls for up to a second per source), and a
    /// running transport clock extrapolates the playhead with no audio clock
    /// behind it, which the user sees as lag and jitter. The loaded song stays loaded;
    /// ReplaceEngine brings it back on recovery.
    /// </summary>
    internal void DeclareDeviceLost(RigConfig cfg)
    {
        _deviceLost = true;
        _deviceLostAtMs = Environment.TickCount64;
        _deviceSeenAgainAtMs = 0;
        var (desired, driver) = DesiredOutputDevice(cfg);
        DeviceRecoveryLog.Lost(_logger, desired, driver);
        _link.StopTransportClock();
        DeviceRecoveryLog.Raise(_logger, _link.DeviceLost(), _link.Sender, "DeviceLost");
        // Then the native sources and the hanging MIDI notes. All sources at
        // once: one at a time they kept the watchdog busy for seconds.
        var pauseStarted = Environment.TickCount64;
        var sources = PauseSourcesAfterDeviceLoss();
        _logger?.Info(AppLogCategory.Audio,
            $"Audio device watchdog: paused {sources} source(s) in {Environment.TickCount64 - pauseStarted} ms.");
    }

    private int PauseSourcesAfterDeviceLoss()
    {
        var pauses = new List<Action>();
        foreach (var playing in _link.PlayingSources())
            if (playing is { } source) pauses.Add(source.Pause);
        ParallelSourcePause.Run(pauses);
        try { _link.ClearScheduledClicks(); } catch { /* ignored */ }
        try { _link.FlushMidiActiveNotes(); } catch { /* ignored */ }
        return pauses.Count;
    }

    private void LogDeviceSeenAgain(RigConfig cfg)
    {
        var (desired, driver) = DesiredOutputDevice(cfg);
        _deviceSeenAgainAtMs = Environment.TickCount64;
        var sinceLoss = _deviceLost ? $" {_deviceSeenAgainAtMs - _deviceLostAtMs} ms after the loss" : string.Empty;
        _logger?.Info(AppLogCategory.Audio,
            $"Audio device watchdog: first probe that sees '{desired}' ({driver}) again{sinceLoss}.");
    }

    private void AttemptDeviceRecovery(RigConfig cfg)
    {
        var (desired, driver) = DesiredOutputDevice(cfg);
        var seenAgainAt = _deviceSeenAgainAtMs;
        var sinceSeen = seenAgainAt > 0 ? $" ({Environment.TickCount64 - seenAgainAt} ms after it was seen again)" : string.Empty;
        _logger?.Info(AppLogCategory.Audio,
            $"Audio device watchdog: '{desired}' ({driver}) is available again{sinceSeen} — reopening the device.");

        var path = DeviceRecoveryPath.Failed;
        var reopenGuard = _link.ReopenGuard();
        try
        {
            path = DeviceRecoveryAttempt.Run(
                () => reopenGuard.Run(TryReopenDeviceInPlace),
                () => !reopenGuard.ReopenAbandoned && EngineCallsBackOnDesiredDevice(cfg),
                () =>
                {
                    if (!reopenGuard.ReopenAbandoned) ReplaceEngineForRecovery(cfg);
                },
                ex => _logger?.Warning(AppLogCategory.Audio,
                    "Audio device watchdog: the device did not come back in place; restarting the engine with the saved configuration.", ex));
        }
        catch (Exception ex)
        {
            _logger?.Error(AppLogCategory.Audio, "Audio device watchdog: engine restart threw.", ex);
        }
        var recovered = path != DeviceRecoveryPath.Failed;

        if (recovered)
        {
            _recovery.NotifyRecoverySucceeded();
            _deviceLost = false;
            var engine = _link.Engine();
            int sr = 0, buf = 0;
            try { sr = engine?.SampleRate ?? 0; buf = engine?.BufferFrames ?? 0; } catch { /* ignored */ }
            var name = _link.ActiveEngineConfig()?.OutputDeviceId;
            if (string.IsNullOrEmpty(name)) name = desired;
            _logger?.Info(AppLogCategory.Audio,
                $"Audio device recovered ({path}). output='{name}', sr={sr}, buf={buf}.");
            DeviceRecoveryLog.Raise(_logger, _link.DeviceReconnected(), _link.Sender,
                new AudioDeviceReconnectedEventArgs(name ?? string.Empty, sr, buf), "DeviceReconnected");
        }
        else
        {
            var gaveUpNow = _recovery.NotifyRecoveryFailed();
            DeviceRecoveryLog.AttemptFailed(_logger, desired, driver);
            if (!gaveUpNow) return;
            DeviceRecoveryLog.GaveUp(_logger, desired, driver);
            DeviceRecoveryLog.Raise(_logger, _link.DeviceRecoveryGaveUp(), _link.Sender, "DeviceRecoveryGaveUp");
        }
    }

    // The user's Retry runs the same attempt as the watchdog, on the thread pool.
    internal void RetryDeviceRecovery()
    {
        if (_link.IsDisposing() || !_deviceLost) return;
        DeviceRecoveryLog.RetryRequested(_logger);
        _recovery.RequestRetry();
        ThreadPool.UnsafeQueueUserWorkItem(static watchdog => watchdog.WatchdogTick(), this, preferLocal: false);
    }

    // The same engine closes and reopens its device; nothing is reloaded. Holds
    // the config gate so a settings apply cannot run at the same time, and counts
    // as an apply so the closed-device report the reopen causes is ignored.
    private JuceDeviceReopenResult TryReopenDeviceInPlace()
    {
        var engine = _link.Engine();
        if (engine == null || _link.IsDisposing()) return JuceDeviceReopenResult.NotOpened;
        var started = Environment.TickCount64;
        Interlocked.Increment(ref _configApplyDepth);
        var gateHeld = Monitor.TryEnter(_link.EngineConfigGate, TimeSpan.FromSeconds(5));
        try
        {
            if (!gateHeld || !ReferenceEquals(engine, _link.Engine())) return JuceDeviceReopenResult.NotOpened;
            // The engine logs which device opened when it was not the saved one.
            var result = engine.ReopenDevice();
            if (result != JuceDeviceReopenResult.Reopened) return result;
            _link.AfterDeviceChangedInPlace(engine);
            _probe.ForgetDeviceClosed(engine);
        }
        finally
        {
            if (gateHeld) Monitor.Exit(_link.EngineConfigGate);
            Interlocked.Decrement(ref _configApplyDepth);
        }
        _logger?.Info(AppLogCategory.Audio,
            $"Audio device watchdog: reopened the device in place in {Environment.TickCount64 - started} ms (sr={engine.SampleRate}, buf={engine.BufferFrames}).");
        return JuceDeviceReopenResult.Reopened;
    }

    private void ReplaceEngineForRecovery(RigConfig cfg)
    {
        var started = Environment.TickCount64;
        // The channel counts come from the last healthy apply: rescanning every
        // driver through a dead engine is slow and tells us nothing new.
        _link.RebuildEngine(cfg);
        _logger?.Info(AppLogCategory.Audio,
            $"Audio device watchdog: the engine rebuild took {Environment.TickCount64 - started} ms.");
    }

    // A device that opened but never calls back (hardware still unplugged) is
    // not a recovery, and a fresh probe cannot tell, so the callback is checked first.
    private bool EngineCallsBackOnDesiredDevice(RigConfig cfg)
    {
        if (!NewEngineCallsBack()) return false;
        var probe = BuildDeviceProbe(cfg);
        return probe.EngineAlive && probe.EngineOnDesiredDevice;
    }
}
