using System.Runtime.InteropServices;
using DotCharter.Localization;
using DotCharter.Tone.Audio.Engine;
using DotCharter.Tone.Audio.Midi;
using DotCharter.Tone.Audio.Vst.Sandbox;
using DotCharter.Tone.Diagnostics;
using JuceSharp;

namespace DotCharter.Tone.Audio.Vst;

/// <summary>
///     The plug-ins of <see cref="JuceAudioPlaybackService" />: the guitar VST chain (in-process, in
///     <see cref="GuitarVstChain" />), the instrument VSTi, and the out-of-process sandbox that hosts both
///     when <c>RigConfig.OutOfProcessVst</c> is on. It owns <c>_vstGate</c>, which serializes every plug-in
///     load and unload and which an engine rebuild and the service's teardown hold for their whole body.
///     <para>
///         It gets the engine host (the engine and the playback gate), the chart MIDI route it hands the
///         instrument bus to, and a question whether the service is being torn down. It never sees the service.
///         Lock order is the service's: the config gate, then <c>_vstGate</c>, then the playback gate, then the
///         MIDI route's gate.
///     </para>
/// </summary>
internal sealed class PluginHost
{
    private readonly AudioEngineHost _host;

    // The playback gate (the host's). The chain and the instrument's queue are written under it.
    private readonly object _gate;

    private readonly ChartMidiRoute _midi;
    private readonly Func<bool> _isDisposing;
    private readonly IAppLogger? _logger;
    private readonly IStatusBarService? _statusBar;
    private readonly ILocalizationService _localization;

    // Single-threaded worker for VST plugin loading/unloading. Native code
    // already dispatches onto the JuceHost message thread, but we keep the
    // managed call off the UI thread (JUCE init + DSP allocation can spend
    // 100ms+) and serialize chain mutations so a flurry of UI changes
    // applies in order.
    private readonly SemaphoreSlim _vstGate = new(1, 1);

    // The in-process chain, its seat/bypass intent and its queued request. It
    // takes _gate and _vstGate from here and reads the engine through the host;
    // a rebuild snapshots and requeues it through TearDownForEngineSwap.
    private readonly GuitarVstChain _guitarVst;

    // The seats' tables live under this gate; the seats and every child call
    // live in _sandbox, which gets this gate and _vstGate handed in.
    private readonly object _sandboxGate = new();
    private readonly VstSandboxHosting _sandbox;

    // Feature flag (RigConfig.OutOfProcessVst). Flipped by ApplySandboxMode;
    // read on many paths, hence volatile.
    private volatile bool _outOfProcessVst;

    // Internal VST3 instrument bus. When loaded, all chart MIDI is routed
    // through it (rendered in the audio thread) instead of WinMM; when no
    // VSTi is loaded we fall back to the WinMM device (e.g. MS GS Wavetable).
    private JuceAudioPlugin? _instrumentPlugin;

    private string? _instrumentPath;

    private bool _instrumentIsAmpleGuitar;

    private bool _instrumentReloadPending;

    // Latency the loaded VSTi reports via JUCE getLatencySamples(), expressed
    // in milliseconds at the engine's current sample rate. The MIDI scheduler
    // adds this to the effective playhead so chart events fire early enough
    // for the plugin's processed audio to arrive in sync with the file/stem
    // path. Re-queried after engine reconfigure (sample-rate / buffer change).
    private double _instrumentLatencyMs;

    // Pending "open editor" intent. Set when the user toggles a plugin's
    // editor *before* its async load finishes; consumed when the load
    // completes so the editor pops up as soon as the plugin is ready
    // (otherwise the UI checkbox stays "on" but no window appears, which
    // looks like the editor is broken).
    private bool _instrumentPendingEditorOpen;

    // Pending VST load. The audio engine is created asynchronously after the
    // app boots, but VST restore from settings happens in parallel on a
    // worker - the load arrives while `_engine == null` and must not be
    // dropped silently (user had to switch to "None" and back to retry).
    // Stash the request so ReplaceEngine drains it once the engine exists.
    private string? _pendingInstrumentLoadPath;

    private bool _instrumentLoadInFlight;

    private double _instrumentVolume = 1.0;

    public PluginHost(AudioEngineHost host, ChartMidiRoute midi, Func<bool> isDisposing, IAppLogger? logger,
        IStatusBarService? statusBar, ILocalizationService localization)
    {
        _host = host;
        _gate = host.Gate;
        _midi = midi;
        _isDisposing = isDisposing;
        _logger = logger;
        _statusBar = statusBar;
        _localization = localization;
        _sandbox = new VstSandboxHosting(_sandboxGate, _vstGate, logger, localization, statusBar)
        {
            Engine = () => _host.Current,
            IsActive = () => !_isDisposing() && _outOfProcessVst,
            IsOutOfProcess = () => _outOfProcessVst,
            SlotLoadChanged = (id, loaded) => GuitarVstSlotLoadChanged?.Invoke(this, (id, loaded)),
            SlotEditorClosed = id => GuitarVstSlotEditorClosed?.Invoke(this, id),
            InstrumentEditorClosed = () => InstrumentVstEditorClosed?.Invoke(this, EventArgs.Empty),
            InstrumentLoadChanged = loaded => InstrumentVstLoadChanged?.Invoke(this, loaded),
            ReportInstrumentLoaded = () => InstrumentVstLoadChanged?.Invoke(this, IsInstrumentVstLoaded),
            TakePendingEditorOpen = id => { lock (_gate) return _guitarVst!.TakePendingEditorOpenLocked(id); },
            ForgetPendingEditorOpen = id => { lock (_gate) _guitarVst!.ForgetPendingEditorOpenLocked(id); },
            SendEditorToggle = SendSandboxEditorToggleAsync,
            LoadInstrumentLocked = path => LoadInstrumentVstSandboxCoreAsync(path, openEditorAfterLoad: false),
        };
        _guitarVst = new GuitarVstChain(_gate, _vstGate, () => _host.Current, logger, statusBar, localization,
            () => _outOfProcessVst, _sandbox.ApplySandboxGuitarChainCoreAsync,
            (id, loaded) => GuitarVstSlotLoadChanged?.Invoke(this, (id, loaded)),
            id => GuitarVstSlotEditorClosed?.Invoke(this, id));
    }

    public event EventHandler<bool>? InstrumentVstLoadChanged;

    public event EventHandler<(Guid SlotId, bool Loaded)>? GuitarVstSlotLoadChanged;

    public event EventHandler<Guid>? GuitarVstSlotEditorClosed;

    public event EventHandler? InstrumentVstEditorClosed;

    /// <summary>Serializes plug-in work. Internal for the sandbox tests, which hold it to park a worker.</summary>
    internal SemaphoreSlim VstGate => _vstGate;

    /// <summary>The sandbox seats, for the tests that drive them directly.</summary>
    internal VstSandboxHosting Sandbox => _sandbox;

    public bool IsOutOfProcess => _outOfProcessVst;

    public bool SandboxInstrumentLoaded => _sandbox.InstrumentLoaded;

    /// <summary>An in-process instrument VSTi has a live handle.</summary>
    public bool HasInProcessInstrument => _instrumentPlugin != null;

    /// <summary>True for an instrument (either side) that is a loaded instrument.</summary>
    public bool HasAnyInstrument => _instrumentPlugin != null || SandboxInstrumentLoaded;

    public bool InstrumentIsAmpleGuitar => _instrumentIsAmpleGuitar;

    public double InstrumentLatencyMs => _instrumentLatencyMs;

    /// <summary>The instrument holds the MIDI route, or is about to: chart MIDI must not open WinMM now.</summary>
    public bool HoldsMidiRoute => _instrumentPlugin != null || _instrumentReloadPending || SandboxInstrumentLoaded;

    public bool IsInstrumentVstLoaded => _instrumentPlugin != null || SandboxInstrumentLoaded;

    public bool IsInstrumentVstLoading
        => _instrumentLoadInFlight || _instrumentReloadPending || _pendingInstrumentLoadPath != null;

    public double InstrumentVolume
    {
        get => _instrumentVolume;
        set
        {
            _instrumentVolume = value;
            try { _host.Current?.SetInstrumentGain(ClampedInstrumentGain); }
            catch { /* ignored */ }
        }
    }

    /// <summary>The instrument bus gain the engine gets, also replayed onto every rebuilt engine.</summary>
    public float ClampedInstrumentGain => (float)Math.Clamp(_instrumentVolume, 0.0, 4.0);

    /// <summary>
    /// True when the app may take the clean (non-TerminateNow) shutdown
    /// path: all plugins live out-of-process, so no VST code runs inside
    /// this process during teardown.
    /// </summary>
    public bool SupportsCleanShutdown
    {
        get
        {
            if (!_outOfProcessVst || _instrumentPlugin != null) return false;
            lock (_gate) return _guitarVst.IsEmptyLocked;
        }
    }

    /// <summary>Test seam: aim the sandbox at a fake engine and fake children, in sandbox mode.</summary>
    internal void ConfigureSandboxForTesting(Func<IJuceAudioEngine?> engine, Func<IVstSandboxHost> createHost,
        Func<TimeSpan, Task>? restartDelay, IVstSandboxStopWait? stopWait, TimeSpan? healthInterval)
    {
        _sandbox.Engine = engine;
        _sandbox.HostFactory = createHost;
        if (restartDelay != null) _sandbox.RestartDelay = restartDelay;
        if (stopWait != null) _sandbox.StopWait = stopWait;
        if (healthInterval != null) _sandbox.HealthInterval = healthInterval.Value;
        _outOfProcessVst = true;
    }

    public bool IsGuitarVstSlotLoaded(Guid id)
    {
        if (_outOfProcessVst)
        {
            lock (_sandboxGate) return _sandbox.SlotOwner(id) != null;
        }
        return _guitarVst.IsSlotLoaded(id);
    }

    public List<VstPluginInfo> ScanVstPlugins() => VstPluginScanner.Scan(_logger);

    public void SetGuitarVstChain(IReadOnlyList<VstChainEntry> entries) => _guitarVst.SetGuitarVstChain(entries);

    public void ToggleGuitarVstSlotEditor(Guid id, bool open)
    {
        if (_outOfProcessVst)
        {
            IVstSandboxHost? host;
            bool loaded;
            lock (_sandboxGate)
            {
                var seat = _sandbox.SlotOwner(id);
                host = seat?.Host;
                loaded = seat != null;
            }
            if (!loaded || host is not { IsRunning: true })
            {
                _guitarVst.RememberPendingEditorOpen(id, open);
                _logger?.Warning(AppLogCategory.Audio,
                    $"VST3 chain editor toggle deferred (sandbox): slot {id} not loaded yet (will auto-{(open ? "open" : "stay-closed")} on completion).");
                return;
            }
            _ = Task.Run(() => _sandbox.SendSandboxOwnedEditorToggleAsync(id.ToString(), open));
            return;
        }

        _guitarVst.ToggleGuitarVstSlotEditor(id, open);
    }

    public void SetGuitarVstSlotBypass(Guid id, bool bypass)
    {
        if (_outOfProcessVst)
        {
            if (!_sandbox.SetSlotBypass(id, bypass)) return;
            _ = Task.Run(() => _sandbox.SendSandboxOwnedBypassAsync(id));
            return;
        }
        _guitarVst.SetGuitarVstSlotBypass(id, bypass);
    }

    public void LoadInstrumentVst(string pluginPath, bool openEditorAfterLoad = false)
        => LoadInstrumentVstCore(pluginPath, openEditorAfterLoad, null);

    private void LoadInstrumentVstCore(string pluginPath, bool openEditorAfterLoad, byte[]? state)
    {
        // Mark that the MIDI route is about to be claimed by an instrument
        // VSTi so that any concurrent ApplyMidiDevice call does not open a
        // WinMM sink that we will immediately tear down.
        if (!string.IsNullOrWhiteSpace(pluginPath))
            _instrumentReloadPending = true;

        // The engine is created lazily by ApplyAudioConfiguration. If the
        // user (or the saved-settings restore) requests an instrument VST
        // before that runs, queue the path so ReplaceEngine can apply it
        // the moment the engine comes up. Without this the very first
        // startup load was silently dropped - the user had to switch
        // the dropdown to "None" and back to retry.
        // Same check-then-act race as the guitar chain above — see the comment
        // there. Under _gate so the queue write cannot land after the engine
        // worker has already drained it.
        bool queued;
        lock (_gate)
        {
            queued = _host.Current == null;
            if (queued)
            {
                _pendingInstrumentLoadPath = string.IsNullOrWhiteSpace(pluginPath) ? null : pluginPath;
                if (openEditorAfterLoad) _instrumentPendingEditorOpen = true;
            }
        }
        if (queued)
        {
            _logger?.Info(AppLogCategory.Audio,
                string.IsNullOrWhiteSpace(pluginPath)
                    ? "Instrument VST3 unload queued: audio engine not yet initialised."
                    : $"Instrument VST3 load queued: '{Path.GetFileName(pluginPath)}' (audio engine not yet initialised).");
            try { InstrumentVstLoadChanged?.Invoke(this, IsInstrumentVstLoaded); } catch { /* ignored */ }
            return;
        }

        _instrumentLoadInFlight = true;
        try { InstrumentVstLoadChanged?.Invoke(this, IsInstrumentVstLoaded); } catch { /* ignored */ }
        var statusTaskId = $"vst-instrument-load:{Path.GetFileName(pluginPath)}";
        _statusBar?.BeginTask(statusTaskId,
            string.IsNullOrWhiteSpace(pluginPath)
                ? _localization["Progress_UnloadingInstrumentVst"]
                : _localization.Format("Progress_LoadingInstrumentVst", Path.GetFileName(pluginPath)),
            indeterminate: true);
        _ = Task.Run(async () =>
        {
            if (!await _vstGate.TryEnterAsync().ConfigureAwait(false))
            {
                _instrumentReloadPending = false;
                _instrumentLoadInFlight = false;
                _statusBar?.CompleteTask(statusTaskId);
                return;
            }
            try
            {
                var engine = _host.Current;
                if (engine == null) return;

                if (_outOfProcessVst)
                {
                    // Sandbox route: the child hosts the VSTi; chart MIDI is
                    // forwarded through the native shared-memory bridge.
                    await LoadInstrumentVstSandboxCoreAsync(pluginPath, openEditorAfterLoad).ConfigureAwait(false);
                    return;
                }

                AttachInProcessInstrumentLocked(engine, pluginPath, openEditorAfterLoad, state);
            }
            catch (Exception ex)
            {
                _logger?.Error(AppLogCategory.Audio, "LoadInstrumentVst failed.", ex);
            }
            finally
            {
                _instrumentReloadPending = false;
                _instrumentLoadInFlight = false;
                _vstGate.Release();
                try { InstrumentVstLoadChanged?.Invoke(this, IsInstrumentVstLoaded); } catch { /* ignored */ }
                _statusBar?.CompleteTask(statusTaskId);
            }
        });
    }

    /// <summary>The in-process half of the instrument load worker: detach, load, attach, then route chart
    /// MIDI to the instrument bus. Caller holds _vstGate.</summary>
    private void AttachInProcessInstrumentLocked(JuceAudioEngine engine, string pluginPath, bool openEditorAfterLoad,
        byte[]? state)
    {
        if (string.IsNullOrWhiteSpace(pluginPath))
        {
            DetachInstrumentLocked();
            return;
        }

        if (_instrumentPlugin != null &&
            string.Equals(_instrumentPath, pluginPath, StringComparison.OrdinalIgnoreCase))
        {
            if (openEditorAfterLoad)
                try { VstPluginFacts.ShowPluginEditorForegrounded(_instrumentPlugin); } catch { /* ignored */ }
            return;
        }

        DetachInstrumentLocked();

        JuceAudioPlugin plugin;
        try { plugin = engine.LoadPlugin(pluginPath); }
        catch (Exception ex)
        {
            _logger?.Warning(AppLogCategory.Audio, $"Failed to load instrument VST3 '{pluginPath}'", ex);
            return;
        }
        try
        {
            VstRebuildState.Restore(plugin, state, plugin.AttachToInstrument);
        }
        catch (Exception ex)
        {
            _logger?.Warning(AppLogCategory.Audio, $"Failed to attach instrument VST3 '{pluginPath}' to bus", ex);
            try { plugin.Dispose(); } catch { /* ignored */ }
            return;
        }
        plugin.EditorClosedByUser += () =>
        {
            _logger?.Info(AppLogCategory.Audio, "Instrument VST editor: closed by user.");
            try { InstrumentVstEditorClosed?.Invoke(this, EventArgs.Empty); } catch { /* ignored */ }
        };
        _instrumentPlugin = plugin;
        _instrumentPath = pluginPath;
        _instrumentIsAmpleGuitar = VstPluginFacts.IsAmpleGuitarPath(pluginPath);
        _midi.ForgetInstrumentChannels();
        try { engine.SetInstrumentGain(ClampedInstrumentGain); } catch { /* ignored */ }
        // Query plugin-reported latency now that prepareToPlay has run
        // inside attachInstrumentPlugin. Convert to ms; the MIDI
        // scheduler will pre-fire events by this amount so the
        // plugin's processed audio aligns with the file path.
        _instrumentLatencyMs = VstPluginFacts.ComputeInstrumentLatencyMs(engine, plugin);
        _logger?.Info(AppLogCategory.Audio,
            $"Instrument VST3 attached: '{Path.GetFileName(pluginPath)}' (ampleGuitar={_instrumentIsAmpleGuitar}, pluginLatency={_instrumentLatencyMs:F2}ms).");

        // Swap MIDI route to the internal instrument bus.
        _midi.BindInstrumentBus(engine);

        if (openEditorAfterLoad || _instrumentPendingEditorOpen)
        {
            try { VstPluginFacts.ShowPluginEditorForegrounded(plugin); } catch { /* ignored */ }
            if (_instrumentPendingEditorOpen)
            {
                _logger?.Info(AppLogCategory.Audio,
                    "Instrument VST editor: opening from deferred toggle (plugin finished loading).");
            }
        }
        _instrumentPendingEditorOpen = false;
    }

    public void ToggleInstrumentVstEditor(bool open)
    {
        if (_outOfProcessVst)
        {
            IVstSandboxHost? host;
            lock (_sandboxGate) host = _sandbox.Seats[0].Host;
            if (!SandboxInstrumentLoaded || host is not { IsRunning: true })
            {
                _instrumentPendingEditorOpen = open && (_instrumentReloadPending || _instrumentLoadInFlight);
                _logger?.Warning(AppLogCategory.Audio,
                    _instrumentPendingEditorOpen
                        ? "Instrument VST editor toggle deferred (sandbox): plugin still loading (will auto-open on completion)."
                        : "Instrument VST editor toggle ignored (sandbox): no instrument VST loaded.");
                return;
            }
            _ = Task.Run(() => _sandbox.SendSandboxOwnedEditorToggleAsync(VstSandboxProtocol.InstrumentSlotId, open));
            return;
        }

        var engine = _host.Current;
        var plugin = _instrumentPlugin;
        if (plugin == null)
        {
            // Plugin still loading (or unloaded). Stash the intent so the
            // editor opens automatically once LoadInstrumentVst finishes.
            // Without this, clicking the toggle while AGPF / BIAS / etc.
            // are still being scanned (which can take 25 s+ on first run)
            // silently drops the request - the UI checkbox stays "on" but
            // no window ever appears, which looks like the editor is
            // broken even though the user has to merely toggle again.
            _instrumentPendingEditorOpen = open && _instrumentReloadPending;
            _logger?.Warning(AppLogCategory.Audio,
                _instrumentReloadPending
                    ? $"Instrument VST editor toggle deferred: plugin still loading (will auto-{(open ? "open" : "stay-closed")} on completion)."
                    : "Instrument VST editor toggle ignored: no instrument VST loaded.");
            return;
        }
        if (engine == null)
        {
            _logger?.Warning(AppLogCategory.Audio,
                "Instrument VST editor toggle ignored: audio engine not initialised.");
            return;
        }
        _ = Task.Run(() =>
        {
            try
            {
                _logger?.Info(AppLogCategory.Audio,
                    $"Instrument VST editor: {(open ? "show" : "hide")}.");
                if (open) VstPluginFacts.ShowPluginEditorForegrounded(plugin);
                else plugin.HideEditor();
            }
            catch (Exception ex) { _logger?.Error(AppLogCategory.Audio, "ToggleInstrumentVstEditor failed.", ex); }
        });
    }

    private void DetachInstrumentLocked()
    {
        var plugin = _instrumentPlugin;
        if (plugin == null)
        {
            _instrumentPath = null;
            // The sandbox instrument owns _instrumentIsAmpleGuitar while it
            // is loaded — don't clobber it from the in-proc no-op path.
            if (!SandboxInstrumentLoaded) _instrumentIsAmpleGuitar = false;
            return;
        }
        _instrumentPlugin = null;
        _instrumentPath = null;
        _instrumentIsAmpleGuitar = false;
        _instrumentLatencyMs = 0.0;

        // Flush stuck notes and swap the sink to null BEFORE the plugin is torn down.
        _midi.ReleaseToNull();

        try { plugin.HideEditor(); } catch { /* ignored */ }
        try { plugin.DetachFromInstrument(); } catch { /* ignored */ }
        try { plugin.Dispose(); } catch { /* ignored */ }

        // Switch MIDI route back to the configured WinMM device (not while tearing down).
        _midi.ReturnToDevice();
    }

    // ------------------------------------------------------------------
    //  Mode switching (called from ApplyAudioConfiguration)
    // ------------------------------------------------------------------

    public void ApplySandboxMode(bool enabled)
    {
        if (enabled == _outOfProcessVst) return;
        if (enabled && (!OperatingSystem.IsWindows() || VstSandboxHost.FindExecutable() == null))
        {
            _logger?.Warning(AppLogCategory.Audio,
                "Out-of-process VST hosting requested but juce_vst_host.exe is unavailable — staying in-process.");
            return;
        }

        _logger?.Info(AppLogCategory.Audio,
            enabled ? "Switching VST hosting to the sandbox process."
                    : "Switching VST hosting back in-process.");

        // Capture the current plugin intent from whichever side is active,
        // flip the flag, then re-apply through the (now re-routed) public
        // entry points. SetGuitarVstChain / LoadInstrumentVst serialize on
        // _vstGate themselves.
        List<VstChainEntry> chain;
        string? instrumentPath;
        if (enabled)
        {
            lock (_gate)
            {
                chain = _guitarVst.EntriesLocked();
                instrumentPath = _instrumentPath;
            }
            // Tear down the in-proc plugins first (strict order, engine alive).
            TearDownInProcPluginsForModeSwitch();
            _outOfProcessVst = true;
            _sandbox.ResetForSandboxMode();
        }
        else
        {
            (chain, instrumentPath) = _sandbox.DesiredForModeSwitch();
            _outOfProcessVst = false;
            _ = Task.Run(async () =>
            {
                if (!await _vstGate.TryEnterAsync().ConfigureAwait(false)) return;
                try { await _sandbox.ShutdownSandboxLockedAsync(disarmBridge: true).ConfigureAwait(false); }
                catch (Exception ex) { _logger?.Warning(AppLogCategory.Audio, "Sandbox shutdown on mode switch failed", ex); }
                finally { _vstGate.Release(); }
            });
        }

        if (chain.Count > 0) SetGuitarVstChain(chain);
        if (!string.IsNullOrEmpty(instrumentPath))
        {
            LoadInstrumentVst(instrumentPath);
        }
        else if (!enabled)
        {
            // leaving sandbox mode with no instrument: nothing to do.
        }
    }

    private void TearDownInProcPluginsForModeSwitch()
    {
        _ = Task.Run(async () =>
        {
            if (!await _vstGate.TryEnterAsync().ConfigureAwait(false)) return;
            try
            {
                try { DetachInstrumentLocked(); } catch { /* ignored */ }
                List<(Guid Id, JuceAudioPlugin Plugin)> snapshot;
                lock (_gate)
                {
                    snapshot = _guitarVst.TakePluginsLocked();
                }
                foreach (var (id, plugin) in snapshot)
                {
                    try { plugin.HideEditor(); } catch { /* ignored */ }
                    try { plugin.DetachFromInput(); } catch { /* ignored */ }
                    try { plugin.Dispose(); } catch { /* ignored */ }
                    try { GuitarVstSlotLoadChanged?.Invoke(this, (id, false)); } catch { /* ignored */ }
                }
            }
            finally { _vstGate.Release(); }
        });
    }

    // ------------------------------------------------------------------
    //  Engine rebuild
    // ------------------------------------------------------------------

    /// <summary>What a rebuild loads back onto the new engine: the guitar chain (with each slot's state
    /// and bypass intent) and the instrument VSTi (path and state).</summary>
    internal sealed record EngineSwapReload(List<VstChainEntry>? GuitarChain, string? InstrumentPath, byte[]? InstrumentState);

    /// <summary>
    ///     Runs an engine swap while holding <c>_vstGate</c>, so a plug-in load never runs against an engine
    ///     being destroyed. Chain apply / instrument load run on workers under _vstGate and (since the chain
    ///     apply stopped holding _gate across native loads) this gate is what guarantees we never destroy the
    ///     engine while a LoadPlugin call is still executing against it. The generous timeout only exists so a
    ///     wedged plugin can't brick device changes forever; 60 s exceeds even a first-run BIAS/AGPF
    ///     sample-library scan.
    /// </summary>
    public void RunEngineSwap(Action swap)
    {
        var vstGateHeld = _vstGate.Wait(TimeSpan.FromSeconds(60));
        if (!vstGateHeld)
        {
            _logger?.Warning(AppLogCategory.Audio,
                "Engine restart proceeding without the VST gate (a plugin load appears wedged after 60 s).");
        }

        try
        {
            // The queued-VST drain at the end of a rebuild only *spawns*
            // workers (they acquire _vstGate themselves once we release it
            // below), so holding the gate across the whole body is safe.
            swap();
        }
        finally
        {
            if (vstGateHeld) _vstGate.Release();
        }
    }

    /// <summary>
    ///     Tear plugins down BEFORE the engine is touched. The native
    ///     dca_engine_destroy has a "force-unload orphaned plugins" fallback,
    ///     but it runs on whatever thread happens to be executing the destroy
    ///     and is unsafe for VST3 plugins that still have live editors / state
    ///     (BIAS FX, Helix, Neural DSP). Skipping the explicit teardown here
    ///     is what made buffer-size changes fast-fail with STATUS_STACK_BUFFER_OVERRUN
    ///     (0xC0000409) when a guitar chain or instrument VSTi was loaded.
    ///     <para>
    ///         DetachInstrumentLocked / HidePluginEditor / DetachPluginFromInput /
    ///         UnloadPlugin must run while the engine is still alive and on a
    ///         non-MM thread (same contract as Dispose()). The chain and
    ///         instrument are snapshotted first so they can be rebuilt against
    ///         the new engine after the swap. <paramref name="stopSource" /> stops
    ///         the audio sources so processBlock() can't race with plugin destructors.
    ///         The caller holds <c>_vstGate</c> (<see cref="RunEngineSwap" />).
    ///     </para>
    /// </summary>
    public EngineSwapReload TearDownForEngineSwap(Action stopSource)
    {
        JuceAudioEngine? engineForTeardown;
        List<(Guid Id, JuceAudioPlugin Plugin, int Player, bool BypassIntent)> chainSnapshot;
        lock (_gate)
        {
            engineForTeardown = _host.Current;
            chainSnapshot = _guitarVst.SnapshotLocked();
        }

        if (engineForTeardown == null) return new(null, null, null);

        List<VstChainEntry>? guitarChainReload = null;
        // Build the rehydration list NOW (before we clear state).
        if (chainSnapshot.Count > 0)
        {
            guitarChainReload = chainSnapshot
                .Select(s => new VstChainEntry
                {
                    Id = s.Id, PluginPath = s.Plugin.Path,
                    State = VstRebuildState.Capture(s.Plugin, _logger),
                    // The APP's recorded intent, never `s.Plugin.Bypass`.
                    // That property answers "not in any seat's input chain",
                    // so a slot the app considers ACTIVE but that is not
                    // attached at this instant — one whose attach threw, one
                    // still parked from a load — snapshots as bypassed and
                    // comes back bypassed on the rebuilt engine, with the UI
                    // still drawing it lit. Same class as the EQ and per-seat
                    // routing replay bugs this file already pays for.
                    Bypass = s.BypassIntent,
                    // Carry the seat across the engine rebuild (ABI v28).
                    Player = s.Player,
                })
                .ToList();
        }

        // Capture the instrument path before DetachInstrumentLocked
        // clears it.
        string? instrumentReload;
        lock (_gate) { instrumentReload = _instrumentPath; }
        var instrumentState = VstRebuildState.Capture(_instrumentPlugin, _logger);

        stopSource();

        // Instrument VSTi: clean teardown (flushes MIDI, swaps to null
        // sink, hides editor, detaches, unloads).
        try { DetachInstrumentLocked(); }
        catch (Exception ex)
        {
            _logger?.Warning(AppLogCategory.Audio,
                "Instrument VSTi teardown before engine swap failed", ex);
        }

        // Guitar chain: strict-order unload while engine is still alive.
        foreach (var slot in chainSnapshot)
        {
            try { slot.Plugin.HideEditor(); } catch { /* ignored */ }
            try { slot.Plugin.DetachFromInput(); } catch { /* ignored */ }
            try { slot.Plugin.Dispose(); } catch { /* ignored */ }
        }
        return new(guitarChainReload, instrumentReload, instrumentState);
    }

    /// <summary>Plugins have been disposed against the soon-to-be-destroyed engine: forget their handles.
    /// The caller holds the playback gate. Keeps the reload's instrument, else the one still recorded.</summary>
    public EngineSwapReload ForgetPluginsLocked(EngineSwapReload reload)
    {
        _guitarVst.ClearLocked();
        _instrumentPlugin = null;
        var instrument = reload.InstrumentPath ?? _instrumentPath;
        _instrumentPath = null;
        return reload with { InstrumentPath = instrument };
    }

    /// <summary>
    ///     Re-arm the sandbox bridge against the new engine. The child process
    ///     (and every plugin loaded in it) survives engine swaps — only the
    ///     kernel-object wiring and the prepared sample rate need refreshing.
    /// </summary>
    public void RearmSandboxAfterEngineSwap()
    {
        if (_host.Current is { } engine && _outOfProcessVst)
            RearmSandboxAfterEngineSwapLocked(engine);
    }

    /// <summary>Re-arms surviving children synchronously; pipe preparation waits behind _vstGate.</summary>
    internal void RearmSandboxAfterEngineSwapLocked(IJuceAudioEngine engine)
    {
        _sandbox.RearmLocked(engine);
        if (SandboxInstrumentLoaded && engine is JuceAudioEngine native) _midi.BindInstrumentBus(native);
    }

    /// <summary>After the new engine is up and the media is back: reload the instrument and drain the work
    /// queued while no engine existed.</summary>
    public void ReloadAfterEngineSwap(EngineSwapReload reload)
    {
        var instrumentReload = reload.InstrumentPath;
        // Re-attach the instrument VSTi against the freshly-built engine so
        // MIDI routing survives device / driver changes.
        if (!string.IsNullOrEmpty(instrumentReload) && _host.Current != null)
        {
            // Set the pending flag *synchronously* so any ApplyMidiDevice
            // call that follows this method (e.g. from ApplyAudioConfiguration)
            // will defer to the VSTi route instead of opening WinMM in the gap.
            _instrumentReloadPending = true;
            LoadInstrumentVstCore(instrumentReload, false, reload.InstrumentState);
        }

        // Drain any VST work that was queued while the engine was being
        // built. This is the startup auto-load path: settings restore fires
        // before the engine exists and stashes the desired plugin/chain
        // here; without this drain the user has to switch the VST dropdown
        // to "None" and back to retry.
        // Take the queues under _gate — the enqueue side (SetGuitarVstChain /
        // LoadInstrumentVst) tests _engine and writes them under the same lock,
        // so this is the other half of that check-then-act. Apply them OUTSIDE
        // the lock: both appliers take _gate themselves.
        string? queuedInstrument = null;
        List<VstChainEntry>? queuedChain = null;
        long queuedChainGeneration = 0;
        lock (_gate)
        {
            if (_host.Current != null)
            {
                queuedInstrument = _pendingInstrumentLoadPath;
                _pendingInstrumentLoadPath = null;
                queuedChain = _guitarVst.MergePendingLocked(reload.GuitarChain, out queuedChainGeneration);
            }
        }

        if (!string.IsNullOrWhiteSpace(queuedInstrument)
            && !string.Equals(queuedInstrument, instrumentReload, StringComparison.OrdinalIgnoreCase))
        {
            _logger?.Info(AppLogCategory.Audio,
                $"Applying queued instrument VST3 load now that engine is up: '{Path.GetFileName(queuedInstrument)}'.");
            LoadInstrumentVst(queuedInstrument, openEditorAfterLoad: false);
        }

        if (queuedChain != null)
        {
            _logger?.Info(AppLogCategory.Audio,
                $"Applying queued guitar VST3 chain now that engine is up ({queuedChain.Count} slot(s)).");
            _guitarVst.QueueGuitarVstChain(queuedChain, queuedChainGeneration);
        }
    }

    /// <summary>The device changed in place (sample rate or block size).</summary>
    public void AfterDeviceChangedInPlace(JuceAudioEngine engine)
    {
        // Re-query the VSTi's reported latency: many plugins
        // re-report after prepareToPlay with a new sample rate.
        if (_instrumentPlugin != null)
            _instrumentLatencyMs = VstPluginFacts.ComputeInstrumentLatencyMs(engine, _instrumentPlugin);
        // Sandbox child (if any) must re-prepare its plugins for
        // the new sample rate / block size.
        _sandbox.NotifyEngineReconfigured();
    }

    // ------------------------------------------------------------------
    //  The sandbox instrument (ABI v50)
    // ------------------------------------------------------------------

    [DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(int dwProcessId);

    /// <summary>Sandbox counterpart of the LoadInstrumentVst worker body. Caller holds _vstGate.
    /// Internal for the sandbox per-seat tests.</summary>
    internal async Task LoadInstrumentVstSandboxCoreAsync(string? pluginPath, bool openEditorAfterLoad)
    {
        var engine = _sandbox.Engine();
        if (engine == null) return;

        if (string.IsNullOrWhiteSpace(pluginPath))
        {
            await UnloadSandboxInstrumentLockedAsync().ConfigureAwait(false);
            return;
        }

        var seat = _sandbox.Seats[0];
        var host = await seat.EnsureAsync(engine).ConfigureAwait(false);

        bool alreadyLoaded;
        lock (_sandboxGate)
        {
            alreadyLoaded = SandboxInstrumentLoaded
                && string.Equals(_sandbox.Seats[0].Desired.InstrumentPath, pluginPath, StringComparison.OrdinalIgnoreCase);
        }

        if (alreadyLoaded)
        {
            if (openEditorAfterLoad)
                await SendSandboxEditorToggleAsync(host, VstSandboxProtocol.InstrumentSlotId, open: true).ConfigureAwait(false);
            return;
        }

        var response = await VstSandboxCalls.TrySendAsync(host,
            new VstSandboxRequest { Op = "loadInstrument", Path = pluginPath }, TimeSpan.FromSeconds(180),
            ex => _logger?.Warning(AppLogCategory.Audio, $"Failed to load instrument VST3 (sandbox) '{pluginPath}'", ex))
            .ConfigureAwait(false);
        if (response == null)
        {
            await seat.StopIfEmptyAsync().ConfigureAwait(false);
            return;
        }
        if (response is not { Ok: true })
        {
            _logger?.Warning(AppLogCategory.Audio,
                $"Instrument VST3 (sandbox) rejected '{pluginPath}': {response.Error ?? "unknown error"}");
            await seat.StopIfEmptyAsync().ConfigureAwait(false);
            return;
        }

        lock (_sandboxGate)
        {
            _sandbox.Seats[0].InstrumentLoaded = true;
            _sandbox.Seats[0].Desired.InstrumentPath = pluginPath;
        }
        _instrumentIsAmpleGuitar = VstPluginFacts.IsAmpleGuitarPath(pluginPath);
        _midi.ForgetInstrumentChannels();
        try { engine.SetInstrumentGain(ClampedInstrumentGain); } catch { /* ignored */ }

        var latencySamples = response.Latency ?? 0;
        var sr = _host.SafeRead(e => e.SampleRate);
        _instrumentLatencyMs = latencySamples > 0 && sr > 0 ? latencySamples * 1000.0 / sr : 0.0;
        _logger?.Info(AppLogCategory.Audio,
            $"Instrument VST3 attached in sandbox: '{response.Name ?? Path.GetFileName(pluginPath)}' " +
            $"(ampleGuitar={_instrumentIsAmpleGuitar}, pluginLatency={_instrumentLatencyMs:F2}ms).");

        // Route chart MIDI to the internal bus — the native engine forwards
        // it through the shared-memory bridge to the child.
        if (engine is JuceAudioEngine native) _midi.BindInstrumentBus(native);

        if (openEditorAfterLoad || _instrumentPendingEditorOpen)
            await SendSandboxEditorToggleAsync(host, VstSandboxProtocol.InstrumentSlotId, open: true).ConfigureAwait(false);
        _instrumentPendingEditorOpen = false;
    }

    /// <summary>Caller holds _vstGate.</summary>
    private async Task UnloadSandboxInstrumentLockedAsync()
    {
        IVstSandboxHost? host;
        bool wasLoaded;
        lock (_sandboxGate)
        {
            host = _sandbox.Seats[0].Host;
            wasLoaded = SandboxInstrumentLoaded;
            _sandbox.Seats[0].InstrumentLoaded = false;
            _sandbox.Seats[0].Desired.InstrumentPath = null;
        }
        if (!wasLoaded)
        {
            await _sandbox.Seats[0].StopIfEmptyAsync().ConfigureAwait(false);
            return;
        }

        _instrumentIsAmpleGuitar = false;
        _instrumentLatencyMs = 0.0;

        // Flush + swap the MIDI sink to null BEFORE the child unloads.
        _midi.ReleaseToNull();

        if (host is { IsRunning: true })
        {
            await VstSandboxCalls.TrySendAsync(host,
                new VstSandboxRequest { Op = "unloadInstrument" }, TimeSpan.FromSeconds(30),
                ex => _logger?.Warning(AppLogCategory.Audio, "Sandbox instrument unload failed", ex))
                .ConfigureAwait(false);
        }

        await _sandbox.Seats[0].StopIfEmptyAsync().ConfigureAwait(false);
        _midi.ReturnToDevice();
    }

    /// <summary>Never throws; a failure is logged. Internal for
    /// <c>SandboxNonBlockingCallTests</c>.</summary>
    internal async Task SendSandboxEditorToggleAsync(IVstSandboxChannel host, string slotId, bool open)
    {
        // Editor windows are top-level HWNDs in the child; Windows only
        // lets the child steal foreground if the current foreground
        // process delegates the right.
        if (open && host.ChildProcessId is { } pid && OperatingSystem.IsWindows())
            try { AllowSetForegroundWindow(pid); } catch { /* ignored */ }
        await VstSandboxCalls.TrySendAsync(host,
            new VstSandboxRequest { Op = open ? "showEditor" : "hideEditor", Slot = slotId }, TimeSpan.FromSeconds(20),
            ex => _logger?.Warning(AppLogCategory.Audio, $"Sandbox editor {(open ? "show" : "hide")}({slotId}) failed", ex))
            .ConfigureAwait(false);
    }

    // ------------------------------------------------------------------
    //  Teardown
    // ------------------------------------------------------------------

    /// <summary>
    ///     Runs the service's teardown while holding <c>_vstGate</c> for the whole of it (an engine rebuild
    ///     does exactly the same).
    ///     <para>
    ///         The old code was `_vstGate.Wait(5s); _vstGate.Release();` — it threw
    ///         the Wait's bool away and released unconditionally, which broke both
    ///         ways. On timeout it released a gate it did not own, so mutual
    ///         exclusion was simply gone and teardown walked into a live
    ///         engine.LoadPlugin(); the loader's own finally then pushed the count
    ///         past max and threw SemaphoreFullException out of a finally, faulting
    ///         the task unobserved. And even on success it released immediately, so
    ///         a chain apply already blocked on the gate would wake up and load
    ///         plugins into an engine we are in the middle of destroying — after
    ///         DisposeSandbox had already run.
    ///     </para>
    ///     <para>
    ///         5 s was never enough anyway: a first-run AGPF/BIAS load takes 25 s+,
    ///         and the sandbox load path waits up to 180 s.
    ///     </para>
    /// </summary>
    public void RunTeardown(Action teardown)
    {
        var vstGateHeld = false;
        try { vstGateHeld = _vstGate.Wait(TimeSpan.FromSeconds(30)); } catch { /* ignored */ }
        if (!vstGateHeld)
        {
            _logger?.Warning(AppLogCategory.Audio,
                "VST gate still held after 30 s at dispose; tearing down anyway.");
        }

        try
        {
            teardown();
        }
        finally
        {
            if (vstGateHeld) { try { _vstGate.Release(); } catch { /* ignored */ } }
            // Only dispose the gate if we actually own it. A loader wedged past
            // the 30 s wait still holds it, and disposing a SemaphoreSlim out
            // from under a waiter turns a slow teardown into an
            // ObjectDisposedException on a pool thread.
            if (vstGateHeld) { try { _vstGate.Dispose(); } catch { /* ignored */ } }
        }
    }

    /// <summary>Synchronous, bounded teardown of every seat before the engine is destroyed.</summary>
    public void DisposeSandbox() => _sandbox.Dispose();

    /// <summary>
    ///     Detach the instrument VST, then proactively unload the guitar VST chain on this
    ///     (non-message-pump) thread, in known order, while the engine is still alive. Hosts
    ///     like BIAS FX, Helix and Neural DSP can access-violate during DLL
    ///     detach if their editor/AudioPluginInstance teardown is interleaved
    ///     with the device-manager shutdown that happens inside engine
    ///     destroy - explicit unload first keeps the order strict. The audio
    ///     path must already be silent.
    /// </summary>
    public void UnloadAllForDispose()
    {
        try { DetachInstrumentLocked(); } catch { /* ignored */ }
        try
        {
            List<JuceAudioPlugin> chainPlugins;
            lock (_gate)
            {
                chainPlugins = _guitarVst.ClearLocked();
            }
            foreach (var p in chainPlugins)
            {
                try { p.HideEditor(); } catch { /* ignored */ }
                try { p.DetachFromInput(); } catch { /* ignored */ }
                try { p.Dispose(); } catch { /* ignored */ }
            }
        }
        catch (Exception ex)
        {
            _logger?.Warning(AppLogCategory.Audio, "Guitar chain teardown failed during dispose", ex);
        }
    }
}
