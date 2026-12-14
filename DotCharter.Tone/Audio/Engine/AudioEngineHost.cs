using DotCharter.Localization;
using DotCharter.Tone.Diagnostics;
using JuceSharp;

namespace DotCharter.Tone.Audio.Engine;

/// <summary>
///     The playback service's one engine slot: the live <see cref="JuceAudioEngine" />, the config that
///     opened its device, the playback gate and the engine-config gate, the create-with-fallback ladder,
///     the in-place reconfigure, and the ordered list of engine state replayed onto every new engine.
///     <para>
///         <b>Adding engine state means registering a replay here.</b> A fresh engine starts on the native
///         defaults, so anything the app set that is not part of <c>JuceEngineConfig</c> is gone unless it
///         is replayed. Seat state (<see cref="AddSeatState" />) is re-asserted on every rebuild AND after
///         an in-place device change; master-bus state (<see cref="AddMasterBusState" />) only on a rebuild,
///         because a reconfigured engine keeps its own. Each replay is guarded on its own: losing one
///         setting must cost the user that setting, never the whole engine.
///     </para>
/// </summary>
internal sealed class AudioEngineHost(IAppLogger? logger, IStatusBarService? statusBar, ILocalizationService localization)
{
    private readonly List<EngineStateReplay> _seatState = [];
    private readonly List<EngineStateReplay> _masterBusState = [];

    // Serializes every engine-CONFIG change against every other one: the in-place
    // reconfigure, the full replace cycle and the 48 kHz-for-neural-amp request.
    // Never Gate (which must not be held across the reconfigure) and a Monitor
    // rather than a semaphore, because a failed in-place reconfigure falls through
    // into the replace on the same thread and that nested acquire must be free.
    private readonly object _engineConfigGate = new();

    private JuceAudioEngine? _engine;

    /// <summary>The playback gate: the engine slot and every piece of state published with it.</summary>
    public object Gate { get; } = new();

    /// <summary>The engine-config gate (see the field comment); taken by <see cref="RunConfigGated" />.</summary>
    public object ConfigGate => _engineConfigGate;

    /// <summary>The live engine, or null before the first build, between a teardown and its rebuild, and after a failed one.</summary>
    public JuceAudioEngine? Current => _engine;

    /// <summary>
    ///     The config that produced the open device. Decides whether a settings change can be applied in
    ///     place (<see cref="TryReconfigureInPlace" />) or needs a full rebuild, and feeds the watchdog's probe.
    /// </summary>
    public JuceEngineConfig? ActiveConfig { get; private set; }

    public IReadOnlyList<EngineStateReplay> SeatState => _seatState;

    public IReadOnlyList<EngineStateReplay> MasterBusState => _masterBusState;

    /// <summary>Per-seat state, replayed on every new engine and after every in-place device change.</summary>
    public void AddSeatState(string name, Action<JuceAudioEngine> replay) => _seatState.Add(new(name, replay));

    /// <summary>Master-bus state, replayed on every new engine after the seat state.</summary>
    public void AddMasterBusState(string name, Action<JuceAudioEngine> replay) => _masterBusState.Add(new(name, replay));

    /// <summary>Re-asserts the seat state on <paramref name="engine" /> (idempotent for the same engine).</summary>
    public void ReplaySeatState(JuceAudioEngine engine) => Replay(_seatState, engine);

    /// <summary>Replays everything onto a freshly built engine: the seat state first, then the master bus.</summary>
    public void ReplayAll(JuceAudioEngine engine)
    {
        Replay(_seatState, engine);
        Replay(_masterBusState, engine);
    }

    private void Replay(List<EngineStateReplay> replays, JuceAudioEngine engine)
    {
        foreach (var replay in replays)
        {
            try { replay.ReplayOnto(engine); }
            catch (Exception ex)
            {
                logger?.Warning(AppLogCategory.Audio,
                    $"Re-applying the {replay.Name} onto the engine failed ({ex.GetType().Name}: {ex.Message}). " +
                    "The engine stays up; that one setting is back at the device default.");
            }
        }
    }

    /// <summary>
    ///     Runs <paramref name="body" /> under the engine-config gate. The wait is bounded so a wedged device
    ///     change cannot brick the next one forever; past it the body runs anyway, with a warning.
    /// </summary>
    public void RunConfigGated(string what, Action body)
    {
        var configGateHeld = Monitor.TryEnter(_engineConfigGate, TimeSpan.FromSeconds(60));
        if (!configGateHeld)
        {
            logger?.Warning(AppLogCategory.Audio,
                $"{what} proceeding without the config gate (another engine change appears wedged after 60 s).");
        }

        try { body(); }
        finally
        {
            if (configGateHeld) Monitor.Exit(_engineConfigGate);
        }
    }

    /// <summary>Empties the slot and returns the engine that was in it. Call under <see cref="Gate" />.</summary>
    public JuceAudioEngine? TakeLocked()
    {
        var outgoing = _engine;
        _engine = null;
        return outgoing;
    }

    /// <summary>Publishes a new engine and the config that opened its device. Call under <see cref="Gate" />.</summary>
    public void PublishLocked(JuceAudioEngine engine, JuceEngineConfig activeConfig)
    {
        _engine = engine;
        ActiveConfig = activeConfig;
    }

    /// <summary>
    ///     Empties the slot after a failed build. The config described the device that engine had open; with
    ///     no engine there is nothing it describes, and leaving it set makes the watchdog's recovery log name a
    ///     device we do not hold. Call under <see cref="Gate" />.
    /// </summary>
    public void ClearLocked()
    {
        _engine = null;
        ActiveConfig = null;
    }

    /// <summary>
    ///     Applies <paramref name="cfg" /> to the running engine without rebuilding it when the policy allows
    ///     (same driver and channel layout). Returns true when the change is handled: reconfigured in place,
    ///     or a failure the caller asked not to escalate. False means the caller must rebuild the engine.
    ///     Call through <see cref="RunConfigGated" />.
    /// </summary>
    public bool TryReconfigureInPlace(JuceEngineConfig cfg, bool allowReplaceFallback, Action<JuceAudioEngine> afterChangedInPlace)
    {
        var engine = _engine;
        var active = ActiveConfig;
        if (engine != null && active != null && EngineConfigPolicy.CanReconfigureInPlace(active, cfg))
        {
            try
            {
                var sr = cfg.SampleRate > 0 ? cfg.SampleRate : 0;
                var buf = cfg.BufferFrames > 0 ? cfg.BufferFrames : 0;
                var outDev = string.IsNullOrEmpty(cfg.OutputDeviceId) ? null : cfg.OutputDeviceId;
                var inDev = string.IsNullOrEmpty(cfg.InputDeviceId) ? null : cfg.InputDeviceId;

                const string taskId = "audio-engine-reconfigure";
                statusBar?.BeginTask(taskId, localization["Progress_UpdatingAudioDevice"], indeterminate: true);
                try
                {
                    engine.Reconfigure(sr, buf, outDev, inDev);
                    ActiveConfig = cfg;
                    afterChangedInPlace(engine);
                    logger?.Info(AppLogCategory.Audio,
                        $"JUCE engine reconfigured in-place. sr={engine.SampleRate}, buf={engine.BufferFrames}, output='{cfg.OutputDeviceId}', input='{cfg.InputDeviceId}'.");
                    return true;
                }
                finally
                {
                    statusBar?.CompleteTask(taskId);
                }
            }
            catch (EntryPointNotFoundException)
            {
                // ABI v7 or older DLL — silently fall back to the full rebuild.
                logger?.Info(AppLogCategory.Audio,
                    "Native DLL predates ABI v8; falling back to full engine restart for settings change.");
            }
            catch (Exception ex)
            {
                if (!allowReplaceFallback)
                {
                    logger?.Warning(AppLogCategory.Audio, "In-place reconfigure failed; leaving the engine as it is.", ex);
                    return true;
                }
                logger?.Warning(AppLogCategory.Audio, "In-place reconfigure failed; falling back to full engine restart.", ex);
            }
        }
        return !allowReplaceFallback;
    }

    /// <summary>
    ///     The ordered engine configurations <see cref="CreateWithFallback" /> tries: the caller's own, then
    ///     progressively weaker ones.
    ///     <para>
    ///         <b>Every attempt carries the CHANNEL COUNTS.</b> They are counts, not device-specific indexes,
    ///         so they survive a change of device and of driver — and dropping them was not a shrug: the
    ///         native side reads <c>input_channels &lt;= 0</c> as "open no capture channels at all"
    ///         (<c>initialiseWithDefaultDevices(inputChannels, outputChannels)</c> in <c>AudioEngine.cpp</c>,
    ///         taken whenever both device ids are empty — which is every fallback below). The WASAPI and
    ///         Default fallbacks left them at 0, so an ASIO interface that was offline at launch cost the user
    ///         their LIVE INPUT entirely — no tuner, no input meter, no judged run — while the log said only
    ///         that the driver had changed.
    ///     </para>
    ///     <para>
    ///         The channel MASKS deliberately do NOT travel: a mask names physical channels of the device the
    ///         user picked, and a fallback device may not have them. <c>OutputChannels</c>/<c>InputChannels</c>
    ///         only ask for the first N, which every device can answer.
    ///     </para>
    ///     Pure, so <c>EngineDeviceWiringTests</c> pins the whole ladder without a device.
    /// </summary>
    public static List<JuceEngineConfig> BuildEngineAttempts(JuceEngineConfig cfg)
    {
        var attempts = new List<JuceEngineConfig> { cfg };

        // Intermediate fallback for ASIO: same driver but with an empty device
        // id, letting JUCE pick the default ASIO device. This recovers from
        // device-name mismatches (e.g. a selected ASIO interface
        // that's been renamed by the driver or temporarily offline) without
        // dropping the user out of ASIO entirely.
        if (cfg.PreferredDriver == AudioDriver.Asio
            && !string.IsNullOrEmpty(cfg.OutputDeviceId))
        {
            attempts.Add(new JuceEngineConfig
            {
                EnableConsoleLog = cfg.EnableConsoleLog,
                PreferredDriver = AudioDriver.Asio,
                OutputDeviceId = string.Empty,
                InputDeviceId = string.Empty,
                SampleRate = cfg.SampleRate,
                BufferFrames = cfg.BufferFrames,
                OutputChannels = cfg.OutputChannels,
                InputChannels = cfg.InputChannels,
            });
        }

        // First non-ASIO fallback: switch to the OS-native low-latency driver.
        // Drop both device ids: the ASIO device name almost never matches a
        // WASAPI endpoint name (e.g. "Focusrite USB ASIO" vs. "Lautsprecher
        // (Focusrite USB Audio)"), so passing it through just produces a
        // confusing "No such device" error in the log before the next attempt
        // succeeds. Let JUCE pick the OS defaults.
        if (cfg.PreferredDriver == AudioDriver.Asio)
        {
            attempts.Add(new JuceEngineConfig
            {
                EnableConsoleLog = cfg.EnableConsoleLog,
                PreferredDriver = AudioDriver.Wasapi,
                OutputDeviceId = string.Empty,
                InputDeviceId = string.Empty,
                SampleRate = cfg.SampleRate,
                BufferFrames = cfg.BufferFrames,
                OutputChannels = cfg.OutputChannels,
                InputChannels = cfg.InputChannels,
            });
        }

        // Last-chance fallback: ask JUCE to pick whatever it can find. The rate
        // and the block size go, because a device that refused them is why we are
        // here at all; the channel COUNTS stay, for the reason above.
        if (cfg.PreferredDriver != AudioDriver.Default)
        {
            attempts.Add(new JuceEngineConfig
            {
                EnableConsoleLog = cfg.EnableConsoleLog,
                PreferredDriver = AudioDriver.Default,
                OutputDeviceId = string.Empty,
                InputDeviceId = string.Empty,
                SampleRate = 0,
                BufferFrames = 0,
                OutputChannels = cfg.OutputChannels,
                InputChannels = cfg.InputChannels,
            });
        }

        return attempts;
    }

    /// <summary>
    /// Try to create a <see cref="JuceAudioEngine"/> with the requested driver,
    /// then progressively fall back if the device or driver is not available.
    /// Order: requested ? WASAPI (Windows) / CoreAudio (mac) / ALSA (linux) ? Default.
    /// Returns null only if every attempt failed. Does not publish the engine.
    /// </summary>
    public JuceAudioEngine? CreateWithFallback(JuceEngineConfig cfg, out JuceEngineConfig usedConfig) =>
        CreateWithFallback(cfg, attempt => new JuceAudioEngine(attempt), out usedConfig);

    /// <summary>The ladder walk with the native create injected, so a test can walk it without a device.</summary>
    internal TEngine? CreateWithFallback<TEngine>(JuceEngineConfig cfg, Func<JuceEngineConfig, TEngine> create,
        out JuceEngineConfig usedConfig) where TEngine : class
    {
        usedConfig = cfg;
        var attempts = BuildEngineAttempts(cfg);

        Exception? lastError = null;
        for (var i = 0; i < attempts.Count; i++)
        {
            var attempt = attempts[i];
            try
            {
                var engine = create(attempt);
                usedConfig = attempt;
                if (i > 0)
                {
                    if (attempt.PreferredDriver == cfg.PreferredDriver)
                    {
                        logger?.Warning(AppLogCategory.Audio,
                            $"Requested ASIO device '{cfg.OutputDeviceId}' unavailable. " +
                            $"Audio engine started on the default ASIO device.");
                    }
                    else
                    {
                        logger?.Warning(AppLogCategory.Audio,
                            $"Requested driver {cfg.PreferredDriver} (output='{cfg.OutputDeviceId}') unavailable. " +
                            $"Audio engine started on fallback driver {attempt.PreferredDriver}.");
                    }
                }
                return engine;
            }
            catch (Exception ex)
            {
                lastError = ex;
                logger?.Warning(AppLogCategory.Audio,
                    $"JUCE engine_create failed (driver={attempt.PreferredDriver}, output='{attempt.OutputDeviceId}')", ex);

                // ASIO drivers can take a short moment to release after a
                // failed open. Sleep briefly before the next attempt so the
                // retry doesn't bounce off the same "device busy" state.
                if (attempt.PreferredDriver == AudioDriver.Asio
                    && i + 1 < attempts.Count)
                {
                    Thread.Sleep(250);
                }
            }
        }

        if (lastError != null)
        {
            logger?.Error(AppLogCategory.Audio,
                "JUCE engine could not be created with any driver.", lastError);
        }

        return null;
    }

    /// <summary>Puts an engine in the slot without a config, the way a test hands the service a null-device engine.</summary>
    internal void SetCurrentForTesting(JuceAudioEngine? engine) => _engine = engine;

    /// <summary>Reads one int off the live engine; 0 with no engine or when the read throws.</summary>
    public int SafeRead(Func<JuceAudioEngine, int> getter)
    {
        var e = _engine;
        if (e == null) return 0;
        try { return getter(e); }
        catch { return 0; }
    }
}
