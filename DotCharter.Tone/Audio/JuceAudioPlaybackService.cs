// The playback service: construction and wiring, one-line forwards to its collaborators, Dispose, the engine rebuild and the config apply.
using DotCharter.Localization;
using DotCharter.Tone.Audio.ChartSynth;
using DotCharter.Tone.Audio.Diagnostics;
using DotCharter.Tone.Audio.Dsp.RsToneConversion;
using DotCharter.Tone.Audio.Engine;
using DotCharter.Tone.Audio.Midi;
using DotCharter.Tone.Audio.Reamp;
using DotCharter.Tone.Diagnostics;
using JuceSharp;

namespace DotCharter.Tone.Audio;

/// <summary>
/// Real <see cref="IAudioPlaybackService"/> backed by the native JUCE engine
/// (<c>JuceSharp.Native</c>). Replaces <see cref="NullAudioPlaybackService"/>
/// once the native DLL is available. Owns one <see cref="JuceAudioEngine"/>
/// (the device + master mixer) and at most one active <see cref="JuceAudioSource"/>
/// (the loaded song).
/// </summary>
public sealed class JuceAudioPlaybackService
    : IAudioPlaybackService, Abstractions.IPlayerInputRouting, Abstractions.INativeTeardownOutcome, IReampEngine,
        IChartSynthEngine, IRigMidiInputSource
{
    private readonly IAppLogger? _logger;

    private readonly IStatusBarService? _statusBar;

    // In-house DSP tone rig (0.16): attached to this engine's native chain so
    // the pedalboard UI can address it. Reattached on every engine (re)create.
    private readonly Dsp.IDspChainService? _dspChain;

    // ABI v28: EVERY seat's tone rig. _dspChain above is seat 0 (player 1) and
    // stays the surface the pedalboard and the RS in-game-tone path drive; this
    // is what makes the engine handle reach players 2..N as well. Null in a
    // native-less/headless build, where _dspChain alone is enough.
    private readonly Dsp.IPlayerDspChains? _dspChains;

    // The engine slot, its config, the create-with-fallback ladder and the rebuild replay list.
    private readonly Engine.AudioEngineHost _host;

    // The host's playback gate, kept under its old name: every job here locks it.
    private readonly object _gate;
    private readonly ClickLevels _clicks = new();

    // The transport: play/pause/seek, the speed, the 4 ms position clock and the latency-compensated playhead.
    private readonly Engine.TransportClock _transport;

    // The output-latency estimate, shared by the playhead, the limiter replay and the device-change refresh.
    private readonly Engine.OutputLatencyCache _latencyCache = new();

    // The song source: the open file, its ownership, the load generations, the media gates and the rebuild re-open.
    private readonly Engine.MasterMediaPlayer _media;

    // The master, input and monitor gains and the three master filters, replayed on every rebuild.
    private readonly Engine.MasterBusMixer _mixer;

    private double _songVolume = 1.0;

    // --- Stem mixer ------------------------------------------------------
    // The stem set, its user mix, the "original mix muted" flag and the stem load gate.
    private readonly Engine.StemPlayer _stemPlayer;

    // Streaming mirror + master-bus limiter: NOT part of JuceEngineConfig, so
    // RegisterEngineStateReplays restores both across engine rebuilds.
    private readonly Engine.MasterBusOutputs _masterBus;

    // The 48 kHz-for-neural-amp and external-insert rate requests, under _engineConfigGate.
    private readonly Engine.DeviceRateRequests _rateRequests;

    // --- MIDI out --------------------------------------------------------
    // Where chart MIDI goes (a WinMM device, the instrument bus or nothing) and its gate.
    private readonly ChartMidiRoute _midiRoute;
    // The chart MIDI preview: scan cursors, note lengths, articulations and the scheduler.
    private readonly ChartMidiPreview _midiPreview;
    // The guitar VST chain, the instrument VSTi and the sandbox, with the VST gate.
    private readonly Vst.PluginHost _plugins;
    // The master bus's parametric EQ section and its engine writes.
    private readonly Equalizer.MasterBusEq _eq;

    /// <summary>Read from the position timer, the watchdog, the health monitor
    /// and the sandbox threads; written once by <see cref="Dispose" />. An
    /// <c>Interlocked</c> flag behind a property, so the check is the volatile
    /// read its comments always promised and two concurrent Disposes cannot both
    /// run the teardown (the check-then-act would race).</summary>
    private int _disposingFlag;

    private bool IsDisposing => Volatile.Read(ref _disposingFlag) != 0;

    public event EventHandler<bool>? InstrumentVstLoadChanged
    {
        add => _plugins.InstrumentVstLoadChanged += value;
        remove => _plugins.InstrumentVstLoadChanged -= value;
    }

    public event EventHandler<(Guid SlotId, bool Loaded)>? GuitarVstSlotLoadChanged
    {
        add => _plugins.GuitarVstSlotLoadChanged += value;
        remove => _plugins.GuitarVstSlotLoadChanged -= value;
    }

    public event EventHandler<Guid>? GuitarVstSlotEditorClosed
    {
        add => _plugins.GuitarVstSlotEditorClosed += value;
        remove => _plugins.GuitarVstSlotEditorClosed -= value;
    }

    public event EventHandler? InstrumentVstEditorClosed
    {
        add => _plugins.InstrumentVstEditorClosed += value;
        remove => _plugins.InstrumentVstEditorClosed -= value;
    }

    private readonly ILocalizationService _localization;

    private readonly Engine.RsAmpTableHandover _rsAmpTable;

    // The audio health monitor's thread (Diagnostics/AudioHealthMonitor): it
    // reads _engine once per poll and nothing else of ours.
    private readonly AudioHealthMonitor _health;

    // ABI v47: each seat's external process insert (ExternalInsert/). Driven through
    // JuceExternalProcessInsert; replayed from RegisterEngineStateReplays.
    private readonly ExternalInsert.ExternalProcessInserts _externalInserts;

    internal ExternalInsert.ExternalProcessInserts ExternalInserts => _externalInserts;

    /// <summary>An engine is up, so the external process insert (ABI v47) can be opened.</summary>
    public bool IsExternalInsertAvailable => _host.Current != null;

    // Test seam: the sandbox aimed at a fake engine and fake children (VstSandboxPerSeatFixture).
    internal JuceAudioPlaybackService(ILocalizationService localization,
        Func<IJuceAudioEngine?> engine, Func<Vst.Sandbox.IVstSandboxHost> createHost,
        Func<TimeSpan, Task>? restartDelay, Vst.Sandbox.IVstSandboxStopWait? stopWait,
        IAppLogger? logger, TimeSpan? healthInterval = null) : this(localization, logger)
        => _plugins.ConfigureSandboxForTesting(engine, createHost, restartDelay, stopWait, healthInterval);

    public JuceAudioPlaybackService(ILocalizationService localization, IAppLogger? logger = null, IStatusBarService? statusBar = null,
        Dsp.IDspChainService? dspChain = null, Dsp.IPlayerDspChains? dspChains = null)
    {
        _host = new Engine.AudioEngineHost(logger, statusBar, localization);
        _gate = _host.Gate;
        _localization = localization;
        _logger = logger;
        _statusBar = statusBar;
        // The plug-ins and the MIDI route ask each other one question each, through these getters.
        _midiPreview = new ChartMidiPreview(() => _host.Current, () => _plugins!.HasAnyInstrument,
            () => _plugins!.InstrumentIsAmpleGuitar);
        _midiRoute = new ChartMidiRoute(_midiPreview, () => _host.Current, () => _plugins!.HoldsMidiRoute,
            () => IsDisposing, logger);
        _plugins = new Vst.PluginHost(_host, _midiRoute, () => IsDisposing, logger, statusBar, localization);
        // The chart synth's request and the re-amp takes: each reads the engine
        // through this getter and replays itself from RegisterEngineStateReplays.
        _chartSynth = new ChartSynth.ChartSynthEngineDriver(logger, () => _host.Current, () => CanRouteInstrumentToRig,
            () => LiveInputPlayerCount);
        _reampTakes = new Reamp.ReampTakes(logger, () => _host.Current);
        // The live input of every seat: capture reads and the per-seat routing,
        // replayed from RegisterEngineStateReplays like the two above.
        _inputRouting = new Engine.LiveInputRouting(logger, () => _host.Current,
            () =>
            {
                _chartSynth.OnLiveSeatsChanged();
                RaiseChartSynthAvailabilityChanged();
            },
            semitones => _inputPitchShiftSemitones = semitones, mode => _inputPitchShiftMode = mode);
        // The song source. It reaches the playhead, the play flag and the song mix through these callbacks.
        _media = new Engine.MasterMediaPlayer(_host, logger, () => IsDisposing, () => EnsureEngine(new JuceEngineConfig()),
            () => _stemPlayer!, () => _transport!.ResetPlayhead(), ApplySongMixLocked,
            (opened, preserve) => _transport!.ActivateSwapped(opened, preserve), () => _transport!.MarkStopped());
        // The stem mixer: it publishes into the engine under _gate and syncs a fresh set to the master.
        _stemPlayer = new Engine.StemPlayer(_gate, _media.OperationGate, logger, () => _host.Current,
            () => EnsureEngine(new JuceEngineConfig()), () => _media.Source, () => _transport!.IsPlaying,
            () => new Engine.StemPlayer.GroupSettings((float)Math.Clamp(_pan, -1.0, 1.0),
                (float)Math.Clamp(_pitchShift, -24.0, 24.0), _transport!.TempoRatio),
            ApplyGain, _media.ClearRebuildStems);
        // The transport reads the song through the media player and reports through the two callbacks.
        _transport = new Engine.TransportClock(_host, _latencyCache, () => _media.Source, _stemPlayer, logger,
            () => IsDisposing, FlushMidiActiveNotes, RaisePositionChanged);
        // The rig's MIDI control input and the chart MIDI preview's edge.
        _rigMidi = new RigMidiInput(_gate, () => _host.Current, () => IsDisposing);
        _chartMidi = new ChartMidiPlayback(_midiRoute, _midiPreview, _host, _plugins, _transport, () => MidiOffsetMs, logger);
        _mixer = new Engine.MasterBusMixer(() => _host.Current);
        _devices = new Engine.AudioDeviceCatalog(logger, () => _host.Current);
        _masterBus = new Engine.MasterBusOutputs(logger, () => _host.Current, _latencyCache);
        // Device disconnect/reconnect watchdog. Cheap probe (device
        // enumeration + a couple of int reads) every few seconds; no-ops
        // until the first ApplyAudioConfiguration provides a config to watch.
        _watchdog = new AudioDeviceWatchdog(new AudioDeviceWatchdogLink(this, () => IsDisposing, () => ReopenGuard,
            () => _host.Current, () => _host.ActiveConfig, _host.ConfigGate, _transport.StopClock,
            () => _stemPlayer.SnapshotSources().Prepend(_media.Source), ClearScheduledClicks,
            () => _chartMidi.FlushActiveNotes(), AfterDeviceChangedInPlace,
            cfg => ApplyAudioConfiguration(cfg, forceEngineReplace: true, reuseRememberedChannelCounts: true),
            () => DeviceLost, () => DeviceReconnected, () => DeviceRecoveryGaveUp), logger);
        _rateRequests = new Engine.DeviceRateRequests(_host.ConfigGate, logger, () => IsDisposing, () => _host.Current,
            () => _host.ActiveConfig, () => ActiveSampleRate, () => _dspChain,
            (cfg, allowReplaceFallback) => ApplyEngineConfig(cfg, allowReplaceFallback),
            () => _watchdog.BeginConfigApply(), () => _watchdog.EndConfigApply());
        // ABI v47: the external process insert, replayed from the same per-seat attach.
        _externalInserts = new ExternalInsert.ExternalProcessInserts(logger,
            () => _host.Current is { } e ? new ExternalInsert.JuceExternalInsertEngine(e) : null,
            _rateRequests.RequestExternalInsertSampleRate);
        // Seat 0 is the one everything pre-v28 talks to; prefer the registry's
        // seat 0 when both are supplied so the two can never disagree.
        _dspChains = dspChains;
        _dspChain = dspChains?.For(0) ?? dspChain;
        // Apply the 48 kHz-for-neural-amp policy whenever the chain composition
        // changes (a namamp node added via the pedalboard, the NAM browser, or a
        // preset apply — every path funnels through JuceDspChainService.AddNode).
        _dspChain?.NodesChanged += _rateRequests.OnDspNodesChanged;

        // Audio health logging (dropouts / stutter / device config). Cheap
        // render-clock poll on a background thread; gated on the Audio log
        // category so the logging switch turns it on and off.
        _eq = new Equalizer.MasterBusEq(logger);
        _health = new AudioHealthMonitor(logger, () => _host.Current, () => IsDisposing, _watchdog.OnEngineReportedDeviceClosed);
        _health.Start();

        // Rocksmith's own amp chains: handed to the engine when the
        // game tables are published, and replayed on every engine build.
        _rsAmpTable = new Engine.RsAmpTableHandover(logger, () => !IsDisposing && _host.Current is not null);
        RegisterEngineStateReplays();
    }

    public bool IsVstEffectEnabled { get; set; }

    public double VstEffectVolume { get; set; }

    public bool IsVstInstrumentEnabled { get; set; }

    public double VstInstrumentVolume
    {
        get => _plugins.InstrumentVolume;
        set => _plugins.InstrumentVolume = value;
    }

    // ----- Plug-ins: forwards to the PluginHost ------------------------------
    public bool IsInstrumentVstLoaded => _plugins.IsInstrumentVstLoaded;

    public bool IsInstrumentVstLoading => _plugins.IsInstrumentVstLoading;

    public bool IsGuitarVstSlotLoaded(Guid id) => _plugins.IsGuitarVstSlotLoaded(id);

    public List<VstPluginInfo> ScanVstPlugins() => _plugins.ScanVstPlugins();

    public void SetGuitarVstChain(IReadOnlyList<VstChainEntry> entries) => _plugins.SetGuitarVstChain(entries);

    public void ToggleGuitarVstSlotEditor(Guid id, bool open) => _plugins.ToggleGuitarVstSlotEditor(id, open);

    public void SetGuitarVstSlotBypass(Guid id, bool bypass) => _plugins.SetGuitarVstSlotBypass(id, bypass);

    public void LoadInstrumentVst(string pluginPath, bool openEditorAfterLoad = false)
        => _plugins.LoadInstrumentVst(pluginPath, openEditorAfterLoad);

    public void ToggleInstrumentVstEditor(bool open) => _plugins.ToggleInstrumentVstEditor(open);

    /// <inheritdoc cref="Vst.PluginHost.SupportsCleanShutdown" />
    public bool SupportsCleanShutdown => _plugins.SupportsCleanShutdown;

    /// <summary>The plug-in host, for the tests that drive the sandbox directly.</summary>
    internal Vst.PluginHost Plugins => _plugins;

    public double MidiOffsetMs { get; set; }

    public bool IsDeviceLost => _watchdog.IsDeviceLost;

    public long DropoutCount => _health.TotalDropouts;

    public AudioDiagnostics Diagnostics { get; } = new();

    public event EventHandler<double>? PositionChanged;

    // Raised by ReportDeviceBufferFrames (the device seam below)
    // whenever the DEVICE settles on a different block size than the last one
    // published. The Audio settings buffer dropdown and the status bar both subscribe, so
    // it must not carry a `#pragma warning disable CS0067`: with warnings-as-errors,
    // deleting the invoke fails the build.
    public event EventHandler<int>? DeviceBufferFramesChanged;

    // Raised by the device watchdog (AudioDeviceWatchdog.cs).
    public event EventHandler? DeviceLost;

    public event EventHandler<AudioDeviceReconnectedEventArgs>? DeviceReconnected;

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposingFlag, 1) != 0) return;
        _dspChain?.NodesChanged -= _rateRequests.OnDspNodesChanged;
        _rsAmpTable.Dispose();
        _health.Stop();
        _watchdog.StopTimer();
        // Timer.Stop()/Dispose() is not a barrier: a recovery tick already
        // inside WatchdogTick keeps running, and its AttemptDeviceRecovery ->
        // ApplyAudioConfiguration -> ReplaceEngineGated walk would publish a
        // BRAND-NEW engine into _engine after DisposeCore has destroyed the old
        // one and nulled the field. Nothing would ever dispose that engine, so
        // the process exits still holding the (exclusive, on ASIO) sound card —
        // the "one survived 32 hours" mode. Wait for the in-flight tick, bounded
        // so a wedged native probe cannot turn a clean exit into a hang; the
        // IsDisposing bails inside ReplaceEngineGated are the second half of
        // this guard and hold even if the wait times out.
        if (!WaitForWatchdogIdle(ReopenGuard.WatchdogDrainBudget)) ReopenGuard.MarkWatchdogStuck();
        _transport.DisposeTimer();
        // Drain any pending VST plugin load/unload work, and KEEP the gate for
        // the whole teardown (ReplaceEngineCore already does exactly this).
        // Why the gate is held, not just drained: PluginHost.RunTeardown.
        _plugins.RunTeardown(() => DisposeCore(destroyEngine: !ReopenGuard.NativeCallLeftRunning));
    }

    // ----- The transport and the playhead: forwards to the TransportClock -----
    public double PlaybackSpeed
    {
        get => _transport.PlaybackSpeed;
        set => _transport.PlaybackSpeed = value;
    }

    public bool IsPlaying => _transport.IsPlaying;

    /// <summary>The transport, for tests that drive it directly.</summary>
    internal Engine.TransportClock Transport => _transport;

    public void Play() => _transport.Play();

    public void Pause() => _transport.Pause();

    public void PauseAt(double timeMs) => _transport.PauseAt(timeMs);

    public void Stop() => _transport.Stop();

    public long SeekGeneration => _transport.SeekGeneration;

    public void SeekTo(double timeMs) => _transport.SeekTo(timeMs);

    public double CurrentTimeMs => _transport.CurrentTimeMs;

    /// <inheritdoc />
    public double AudibleSpanMs(double wallMs) => _transport.AudibleSpanMs(wallMs);

    public double AudioDelayMs
    {
        get => _transport.AudioDelayMs;
        set => _transport.AudioDelayMs = value;
    }

    public double EstimatedOutputLatencyMs => _transport.EstimatedOutputLatencyMs;

    public double MeasuredOutputLatencyMs => EstimatedOutputLatencyMs;

    public double RawPlayheadMs => _transport.RawPlayheadMs;

    public long OutputFramesWritten => -1;

    public bool TryScheduleClick(int clickType, double transportMs) => _transport.TryScheduleClick(clickType, transportMs);

    public void ClearScheduledClicks() => _transport.ClearScheduledClicks();

    public bool TryScheduleCalibrationClap(out long audibleHostTicks) => _transport.TryScheduleCalibrationClap(out audibleHostTicks);

    public void PlayMetronomeTick(bool isMeasure) => ClickLevels.Play(_host.Current, isMeasure ? JuceClickType.Downbeat : JuceClickType.Beat);

    public void PlayClap() => ClickLevels.Play(_host.Current, JuceClickType.Clap);

    public void SetClickVolumes(double metronome, double clap) => _clicks.Set(metronome, clap, _host.Current);

    public IDisposable HoldFullClapLevel() => _clicks.HoldFullClap(() => _host.Current);

    public int ActiveSampleRate => _host.SafeRead(e => e.SampleRate);

    public int ActualBufferFrames => _host.SafeRead(e => e.BufferFrames);

    /// <inheritdoc />
    public bool TryGetCallbackLoad(out AudioCallbackLoad load)
    {
        load = default;
        var engine = _host.Current;
        if (engine == null) return false;
        try
        {
            if (!engine.TryGetCallbackLoad(out var native)) return false;
            load = new AudioCallbackLoad(native.Average, native.Peak);
            return true;
        }
        catch (ObjectDisposedException)
        {
            return false;
        }
    }

    // The transport's report: one call per position tick, allocation-free (a method group bound once).
    private void RaisePositionChanged(double positionMs) => PositionChanged?.Invoke(this, positionMs);

    // ----- MIDI: forwards to RigMidiInput (the rig's control input) and ChartMidiPlayback (the chart preview) -----
    private readonly RigMidiInput _rigMidi;
    private readonly ChartMidiPlayback _chartMidi;

    public event Action<int, int, int, int>? RigMidiControlReceived
    {
        add => _rigMidi.RigMidiControlReceived += value;
        remove => _rigMidi.RigMidiControlReceived -= value;
    }

    public event Action<int, int, int>? RigMidiProgramReceived
    {
        add => _rigMidi.RigMidiProgramReceived += value;
        remove => _rigMidi.RigMidiProgramReceived -= value;
    }

    public event Action<int, int, int, int>? RigMidiNoteReceived
    {
        add => _rigMidi.RigMidiNoteReceived += value;
        remove => _rigMidi.RigMidiNoteReceived -= value;
    }

    public event Action? RigMidiInputStatusChanged
    {
        add => _rigMidi.RigMidiInputStatusChanged += value;
        remove => _rigMidi.RigMidiInputStatusChanged -= value;
    }

    public int RigMidiInputGeneration => _rigMidi.RigMidiInputGeneration;

    public bool RigMidiInputConnected => _rigMidi.RigMidiInputConnected;

    public string? RigMidiInputError => _rigMidi.RigMidiInputError;

    public IReadOnlyList<string> GetRigMidiInputs() => _rigMidi.GetRigMidiInputs();

    public bool SelectRigMidiInput(string? deviceName) => _rigMidi.SelectRigMidiInput(deviceName);

    public void SetMidiInstrument(int program) => _midiRoute.SetProgram(program);

    private void FlushMidiActiveNotes(double? resumeAtRawMs) => _chartMidi.FlushActiveNotes(resumeAtRawMs);

    public void UpdateMidiNotes(double rawPlayheadMs, IList<GuitarNote> activeChartNotes,
        IList<Chord> activeChartChords, Arrangement currentArrangement, double bpm, IList<BeatMarker> beats,
        IList<HandShape>? handShapes = null)
        => _chartMidi.UpdateNotes(rawPlayheadMs, activeChartNotes, activeChartChords, currentArrangement, bpm, beats, handShapes);

    // ----- The song source: forwards to the MasterMediaPlayer -----------------
    /// <summary>The open master's display path, empty after native-source teardown.</summary>
    public string CurrentAudioPath => _media.CurrentPath;

    public long CurrentMediaGeneration => _media.CurrentGeneration;

    public bool OwnsMedia(string path, long generation) => _media.OwnsMedia(path, generation);

    public bool RunIfOwned(string path, long generation, Action act) => _media.RunIfOwned(path, generation, act);

    public Task LoadTemporaryAudioAsync(string filePath, CancellationToken cancellationToken, out long generation)
        => _media.LoadTemporaryAsync(filePath, cancellationToken, out generation);

    public Task<bool> TryRestoreAudioAsync(string? path, string ownedPath, long generation, double position)
        => _media.TryRestoreAsync(path, ownedPath, generation, position, Stop, SeekTo);

    public Task LoadAudioAsync(string filePath) => _media.LoadAsync(filePath, CancellationToken.None);

    Task IPlaybackTransport.LoadAudioAsync(string filePath, CancellationToken cancellationToken)
        => _media.LoadAsync(filePath, cancellationToken);

    public Task LoadAudioFromMemoryAsync(ReadOnlyMemory<byte> bytes, string formatHint, string? displayPath = null)
        => _media.LoadFromMemoryAsync(bytes, formatHint, displayPath);

    public double GetTotalAudioLengthMs() => _transport.TotalLengthMs();

    public Task<WaveformSamples> GenerateWaveformAsync(string filePath) => AudioWaveformGeneration.GenerateAsync(filePath, _logger);

    public void FreeMasterAudio() => _media.FreeMaster();

    public void FreeAudio() => _media.Free();

    /// <summary>The song source, for tests that drive it directly.</summary>
    internal Engine.MasterMediaPlayer Media => _media;

    // The media player's callback, run under _gate: a published song takes the current gain, pan, pitch and tempo.
    private void ApplySongMixLocked(JuceAudioSource opened)
    {
        ApplyGain();
        try { opened.Pan = (float)Math.Clamp(_pan, -1.0, 1.0); } catch { /* ignored */ }
        try { opened.PitchSemitones = (float)Math.Clamp(_pitchShift, -24.0, 24.0); } catch { /* ignored */ }
        try { opened.TempoRatio = _transport.TempoRatio; } catch { /* ignored */ }
    }

    // ----- Multi-track stem mixer: forwards to the StemPlayer ----------------
    public bool HasStems => _stemPlayer.HasStems;

    public IReadOnlyList<string> LoadedStemNames => _stemPlayer.LoadedStemNames;

    public Task LoadStemsAsync(IReadOnlyList<StemLoadRequest> stems) => _stemPlayer.LoadAsync(stems);

    public void ClearStems() => _stemPlayer.Clear();

    public void SetStemVolume(string name, double linearGain) => _stemPlayer.SetVolume(name, linearGain, _songVolume);

    public void SetStemMute(string name, bool muted) => _stemPlayer.SetMute(name, muted, _songVolume);

    public void SetStemSolo(string name, bool soloed) => _stemPlayer.SetSolo(name, soloed);

    public void SetMasterMixMuted(bool muted) => _stemPlayer.SetMasterMixMuted(muted);

    /// <summary>The stem mixer, for tests that drive it directly.</summary>
    internal Engine.StemPlayer StemPlayer => _stemPlayer;

    // Test observer: a rebuild's engine started, media not replayed.
    internal Action? RebuildReplayHook { get; set; }

    internal bool HasPendingMediaRebuild => _media.HasPendingRebuild;

    // Test seams: bring up a given (null-device) engine and read the engine the stems
    // publish into (StemPlayer.OpenedHook runs code between the decode and the publication).
    internal void ReplaceEngineForTesting(JuceEngineConfig cfg) => ReplaceEngine(cfg);

    internal JuceAudioEngine? EngineForTesting
    {
        get => _host.Current;
        set => _host.SetCurrentForTesting(value);
    }

    internal DeviceReopenGuard ReopenGuard => _reopenGuard ??= new DeviceReopenGuard(_logger);
    private DeviceReopenGuard? _reopenGuard;

    /// <inheritdoc />
    public bool TeardownLeftNativeCallRunning => ReopenGuard.NativeCallLeftRunning;

    private void DisposeCore(bool destroyEngine)
    {
        // Stop the sandbox child first (graceful quit + kill fallback) and
        // disarm the shared-memory bridge while the engine is still alive.
        try { _plugins.DisposeSandbox(); } catch { /* ignored */ }
        // Stop the audio callback FIRST so plugin destructors (HidePluginEditor /
        // DetachPluginFromInput / UnloadPlugin below) cannot race with the
        // audio thread still calling processBlock through the plugin. Doing
        // this in the previous order (detach plugin first, stop source second)
        // could cause STATUS_STACK_BUFFER_OVERRUN crashes inside the VST DLL
        // when the host UI was closed while a song was loaded.
        try { _media.Source?.Stop(); } catch { /* ignored */ }
        _stemPlayer.StopAll();
        // Now detach the instrument VST and unload the guitar chain, in that
        // order; the audio path is silent so the plugin's editor + processor
        // can be torn down on this thread without racing the mixer.
        _plugins.UnloadAllForDispose();
        _midiRoute.Close();
        lock (_media.OperationGate)
            lock (_gate)
            {
                _media.FreeLocked();
                try { AttachDspChainsToEngine(null); } catch { /* ignored */ }
                try { _rigMidi.CloseLocked(); } catch { /* engine disposal also owns MIDI children */ }
                if (!destroyEngine) ReopenGuard.LogEngineLeftAlive();
                try { if (destroyEngine) _host.Current?.Dispose(); }
                catch (Exception ex)
                {
                    _logger?.Warning(AppLogCategory.Audio, "Engine dispose threw", ex);
                }
                _host.TakeLocked();
            }
    }

    // ----- re-amp's seam (ABI v37) — the DI recorder's positional capture read, and the per-seat injected take forwarded to ReampTakes (which also replays it onto a rebuilt engine).
    // The takes and every engine write of them live in ReampTakes; it reads the
    // engine through the same one volatile read of _engine this partial made. The
    // rebuild replays them from RegisterEngineStateReplays (_reampTakes.ReplayTakesTo).
    private readonly ReampTakes _reampTakes;

    /// <inheritdoc />
    public bool IsReampAvailable => _host.Current != null;

    /// <inheritdoc />
    public int ReampSampleRate => InputSampleRate;

    /// <inheritdoc />
    public bool TryGetCaptureTotal(int player, out ulong total)
        => TryGetPlayerInputCaptureSync(player, out total, out _);

    /// <inheritdoc />
    public int ReadCaptureFrom(int player, ulong from, Span<float> dest, out ulong first) =>
        _reampTakes.ReadCaptureFrom(player, from, dest, out first);

    /// <inheritdoc />
    public bool LoadTake(int player, float[] mono, int sampleRate, bool loop) => _reampTakes.LoadTake(player, mono, sampleRate, loop);

    /// <inheritdoc />
    public bool HasTake(int player) => _reampTakes.HasTake(player);

    /// <inheritdoc />
    public void ClearTake(int player) => _reampTakes.ClearTake(player);

    /// <inheritdoc />
    public bool SetTakePlaying(int player, bool playing) => _reampTakes.SetTakePlaying(player, playing);

    /// <inheritdoc />
    public bool SetTakeLoop(int player, bool loop) => _reampTakes.SetTakeLoop(player, loop);

    /// <inheritdoc />
    public bool SeekTake(int player, double seconds) => _reampTakes.SeekTake(player, seconds);

    /// <inheritdoc />
    public bool TryGetTakeStatus(int player, out ReampTransportStatus status) => _reampTakes.TryGetTakeStatus(player, out status);

    // ----- the chart synth's seam (ABI v38/v40) — IChartSynthEngine forwarded to ChartSynthEngineDriver (the request, its push chain and its rebuild replay), the availability event, and the song clock.
    // The request and every engine write of it live in the driver; it reads the
    // engine through the same one volatile read of _engine this partial made, and
    // the instrument route through the sandbox flag. The rebuild replays it from
    // RegisterEngineStateReplays (_chartSynth.ReplayTo).
    private readonly ChartSynthEngineDriver _chartSynth;

    /// <inheritdoc />
    public bool IsChartSynthAvailable => _host.Current != null;

    /// <inheritdoc />
    public event EventHandler? ChartSynthAvailabilityChanged;

    // ReplaceEngine's finally: every (re)build ends here, whether it published an
    // engine, failed, or returned early because the service is being disposed.
    private void RaiseChartSynthAvailabilityChanged() => ChartSynthAvailabilityChanged?.Invoke(this, EventArgs.Empty);

    /// <inheritdoc />
    public bool IsChartSynthEnabled => _chartSynth.IsEnabled;

    /// <inheritdoc />
    public void SetChartSynthEnabled(bool enabled) => _chartSynth.SetEnabled(enabled);

    /// <inheritdoc />
    public ChartSynthVoice ChartSynthVoice => _chartSynth.Voice;

    /// <inheritdoc />
    public bool IsChartSynthVoiceAvailable(ChartSynthVoice voice) => ChartSynthEngineDriver.IsVoiceAvailable(voice);

    /// <inheritdoc />
    public bool TrySetChartSynthVoice(ChartSynthVoice voice) => _chartSynth.TrySetVoice(voice);

    /// <inheritdoc />
    public ChartSynthInstrument GuitarInstrument => _chartSynth.GuitarInstrument;

    /// <inheritdoc />
    public ChartSynthInstrument BassInstrument => _chartSynth.BassInstrument;

    /// <inheritdoc />
    public bool TrySetChartSynthInstrument(ChartSynthInstrument instrument) => _chartSynth.TrySetInstrument(instrument);

    /// <inheritdoc />
    public ChartSynthModelInfo? GetChartSynthModelInfo(ChartSynthModel model) => _chartSynth.GetModelInfo(model);

    /// <inheritdoc />
    public float ChartSynthGain
    {
        get => _chartSynth.Gain;
        set => _chartSynth.Gain = value;
    }

    /// <inheritdoc />
    public long? UploadedChartFingerprint => _chartSynth.UploadedFingerprint;

    /// <inheritdoc />
    public bool UploadChartNotes(ChartNoteUpload upload) => _chartSynth.UploadNotes(upload);

    /// <inheritdoc />
    public bool CanRouteInstrumentToRig => !_plugins.IsOutOfProcess;

    /// <inheritdoc />
    public bool RouteInstrumentToRig
    {
        get => _chartSynth.RouteInstrumentToRig;
        set => _chartSynth.RouteInstrumentToRig = value;
    }

    /// <inheritdoc />
    public bool CanRouteChartToSeats => _chartSynth.CanRouteToSeats;

    /// <inheritdoc />
    public ChartSoundSeatRoute ChartSeatRoute
    {
        get => _chartSynth.SeatRoute;
        set => _chartSynth.SeatRoute = value;
    }

    /// <inheritdoc />
    public bool ChartSynthPlaysSongTones
    {
        get => _chartSynth.PlaysSongTones;
        set => _chartSynth.PlaysSongTones = value;
    }

    /// <inheritdoc />
    public bool TryGetChartSynthStatus(out ChartSynthStatus status) => _chartSynth.TryGetStatus(out status);

    /// <summary>
    ///     Blocks until every queued chart-synth push has reached the engine (60 s
    ///     cap — a deadlock detector). For tests and for a caller that must read
    ///     the engine state its own change produced.
    /// </summary>
    internal void WaitForChartSynthPushes() => _chartSynth.WaitForPushes();

    // ----- the device seam — forwards to AudioDeviceCatalog (enumeration, probing, channel counts, process priority) and AudioDeviceWatchdog (loss and recovery), and reports the device's block size.
    private readonly AudioDeviceCatalog _devices;

    public DeviceManager DeviceManager => _devices.DeviceManager;

    /// <summary>Remembers the last block size handed to
    /// <see cref="DeviceBufferFramesChanged" /> so the event fires once per real
    /// change. See <see cref="DeviceBufferReporter" /> for why it exists at all.</summary>
    private readonly DeviceBufferReporter _bufferReporter = new();

    /// <summary>
    ///     Publishes the block size the DEVICE settled on, whenever it differs
    ///     from the last one published. The three callers are the three moments a
    ///     device's block size can change: a full engine bring-up, an in-place
    ///     <c>Reconfigure</c>, and the user closing the driver's own ASIO control
    ///     panel.
    ///     <para>
    ///         <b><see cref="DeviceBufferFramesChanged" /> must be raised</b> — never
    ///         hidden behind a <c>#pragma warning disable CS0067</c> — because
    ///         <c>AudioSettingsViewModel</c> and the status bar both subscribe.
    ///         Otherwise the settings dropdown would show the REQUESTED size for the
    ///         life of the session, which is exactly what that view model's own
    ///         comment ("showing the requested value while the driver runs at a
    ///         different value is misleading") says must not happen.
    ///     </para>
    ///     Throw-free: a diagnostic must never cost the caller its device change.
    /// </summary>
    private void ReportDeviceBufferFrames(JuceAudioEngine? engine)
    {
        if (engine == null) return;
        int frames;
        try { frames = engine.BufferFrames; }
        catch { return; }
        if (!_bufferReporter.TryObserve(frames)) return;
        try { DeviceBufferFramesChanged?.Invoke(this, frames); }
        catch (Exception ex)
        {
            _logger?.Warning(AppLogCategory.Audio,
                "DeviceBufferFramesChanged subscriber threw", ex);
        }
    }

    public void EnsureAsioDevicesProbed(RigConfig config) => _devices.EnsureAsioDevicesProbed();

    public void EnsureWasapiDevicesProbed(RigConfig config) => _devices.EnsureWasapiDevicesProbed();

    public bool TryOpenAsioControlPanel(IntPtr parentWindowHandle, out string? error)
    {
        var e = _host.Current;
        if (e == null) { error = "Audio engine not initialized."; return false; }
        var ok = e.TryShowAsioControlPanel(parentWindowHandle, out error);
        // The panel is MODAL, so by the time it returns the user may have pinned
        // the driver to a different block size — the case AudioSettingsViewModel's
        // buffer-row comment is written about. Publish whatever the device is on
        // now; the reporter drops it when nothing moved.
        ReportDeviceBufferFrames(e);
        return ok;
    }

    public List<string> GetWasapiOutputDevices() => _devices.GetWasapiOutputDevices();

    public List<string> GetAsioDevices() => _devices.GetAsioDevices();

    public List<string> GetWasapiInputDevices() => _devices.GetWasapiInputDevices();

    public List<string> GetAsioInputDevices() => _devices.GetAsioInputDevices();

    public IReadOnlyList<Midi.MidiOutputDeviceInfo> GetMidiOutputDevices() => Midi.WinMMMidiOutput.EnumerateDevices();

    public int GetInputDeviceChannelCount(string driver, string deviceName) =>
        _devices.GetInputDeviceChannelCount(driver, deviceName);

    public int GetOutputDeviceChannelCount(string driver, string deviceName) =>
        _devices.GetOutputDeviceChannelCount(driver, deviceName);

    public IReadOnlyList<string> GetOutputChannelNames(string driver, string deviceName) =>
        _devices.GetChannelNames(driver, deviceName, input: false);

    public IReadOnlyList<string> GetInputChannelNames(string driver, string deviceName) =>
        _devices.GetChannelNames(driver, deviceName, input: true);

    // The device watchdog: the probe, the loss and the recovery live in AudioDeviceWatchdog.
    private readonly AudioDeviceWatchdog _watchdog;

    /// <summary>Bounded wait for an in-flight watchdog tick (see <see cref="DeviceReopenGuard.WaitForIdle"/>).</summary>
    internal bool WaitForWatchdogIdle(TimeSpan budget) => _watchdog.WaitForWatchdogIdle(budget);

    internal void DeclareDeviceLost(RigConfig cfg) => _watchdog.DeclareDeviceLost(cfg);

    public bool IsDeviceRecoveryGaveUp => _watchdog.IsDeviceRecoveryGaveUp;

    public event EventHandler? DeviceRecoveryGaveUp;

    public Task<PnpAudioDevice?> FindRestartableDeviceAsync() => _watchdog.WatchedConfig is { } cfg
        ? new PnpUtilAudioDeviceRestarter(_logger).FindAsync(cfg) : Task.FromResult<PnpAudioDevice?>(null);

    public Task<bool> RestartDeviceAsync(PnpAudioDevice device) => new PnpUtilAudioDeviceRestarter(_logger).RestartAsync(device);

    // The user's Retry runs the same attempt as the watchdog, on the thread pool.
    public void RetryDeviceRecovery() => _watchdog.RetryDeviceRecovery();

    // The live input of every seat: capture reads and the ABI v28 per-player routing live in LiveInputRouting.
    private readonly LiveInputRouting _inputRouting;

    public int ReadInputCapture(float[] destination) => _inputRouting.ReadInputCapture(destination);

    public int ReadInputCapture(float[] destination, out ulong streamPosition) =>
        _inputRouting.ReadInputCapture(destination, out streamPosition);

    public int ReadInputCaptureWindow(float[] destination) => _inputRouting.ReadInputCaptureWindow(destination);

    public bool TryGetInputCaptureSync(out ulong capturedSamples, out long hostTicks) =>
        _inputRouting.TryGetInputCaptureSync(out capturedSamples, out hostTicks);

    public int InputSampleRate => _inputRouting.InputSampleRate;

    /// <inheritdoc />
    public void SetLiveInputOverride(LiveInputSeatLayout layout) => _inputRouting.SetLiveInputOverride(layout);

    /// <inheritdoc />
    public void RestoreLiveInputBaseline() => _inputRouting.RestoreLiveInputBaseline();

    /// <inheritdoc />
    public void SetPlayerInputPitchShift(int player, double semitones) => _inputRouting.SetPlayerInputPitchShift(player, semitones);

    /// <inheritdoc />
    public void SetPlayerInputPitchShiftMode(int player, int mode) => _inputRouting.SetPlayerInputPitchShiftMode(player, mode);

    /// <inheritdoc />
    /// <remarks>
    ///     There is an engine, so there are the v31 entry points: the ABI version
    ///     is compared for EQUALITY at open, so a DLL without them never becomes
    ///     an engine at all. The property exists so a surface ASKS instead of
    ///     assuming — the rule the parametric EQ is gated by.
    /// </remarks>
    public bool SupportsPerPlayerDropTune => _host.Current != null;

    /// <inheritdoc />
    public int ReadPlayerInputCaptureStream(int player, Span<float> destination, out ulong streamPosition) =>
        _inputRouting.ReadPlayerInputCaptureStream(player, destination, out streamPosition);

    /// <inheritdoc />
    public int ReadPlayerInputCaptureWindow(int player, float[] destination) =>
        _inputRouting.ReadPlayerInputCaptureWindow(player, destination);

    /// <inheritdoc />
    public int LiveInputPlayerCount => _inputRouting.PlayerCount;

    /// <inheritdoc />
    public bool TryGetPlayerInputCaptureSync(int player, out ulong capturedSamples, out long hostTicks) =>
        _inputRouting.TryGetPlayerInputCaptureSync(player, out capturedSamples, out hostTicks);

    /// <inheritdoc />
    public float GetAndResetPlayerInputPeak(int player) => _inputRouting.GetAndResetPlayerInputPeak(player);

    // ----- master-bus mixer state — song/input/monitor gain, pan, pitch shift and the three fixed high/low/band-pass filters.
    public double Volume
    {
        get => _mixer.Volume;
        set
        {
            lock (_gate) ApplyGain();
            _mixer.Volume = value;
        }
    }

    public double SongVolume
    {
        get => _songVolume;
        set { lock (_gate) { _songVolume = value; ApplyGain(); } }
    }

    private void ApplyGain()
    {
        // Caller must hold _gate. The stem player iterates its stems here; LoadStemsAsync and
        // ClearStems mutate the dict under the same lock, so this is safe as
        // long as our callers obey the contract.
        // When any stem is soloed the user wants ONLY that stem audible; that
        // means the original master mix must drop out too, regardless of the
        // explicit master-mute toggle (the toggle is restored as soon as the
        // solo is released).
        var src = _media.Source;
        if (src != null)
        {
            var silenced = _stemPlayer.SilencesMasterLocked;
            try { src.Volume = silenced ? 0f : (float)Math.Clamp(_songVolume, 0.0, 4.0); }
            catch { /* source disposed mid-call */ }
        }
        _stemPlayer.ApplyGainsLocked(_songVolume);
    }

    public double InputVolume
    {
        get => _mixer.InputVolume;
        set => _mixer.InputVolume = value;
    }

    public double MonitorVolume
    {
        get => _mixer.MonitorVolume;
        set => _mixer.MonitorVolume = value;
    }

    private double _inputPitchShiftSemitones;

    /// <summary>
    ///     Seat 0's drop-tune pedal. Since ABI v31 that is literally what it is:
    ///     it goes through <see cref="SetPlayerInputPitchShift" />, so the seat-0
    ///     value, the state the engine rebuild replays and whatever a per-seat
    ///     surface shows are ONE value rather than two that drift.
    /// </summary>
    public double InputPitchShiftSemitones
    {
        get => _inputPitchShiftSemitones;
        set => SetPlayerInputPitchShift(0, value);
    }

    private int _inputPitchShiftMode;

    /// <summary>
    ///     Seat 0's drop-tune splice-lag mode.
    ///     <para>
    ///         <b>It must not be clamped to <c>value == 1 ? 1 : 0</c></b>, which is
    ///         the old two-engine scale — the LIVE push of "Smooth"
    ///         (2) would store and send Tight (0). That is the same shape
    ///         <c>DropTunerEngineMap</c> exists to end, and it would hide HERE
    ///         because the config write is correct: choosing Smooth works after an
    ///         app restart, so the one mode you would restart to audition was the
    ///         one you could not hear. The range is 0..2 and the native export
    ///         REJECTS anything else.
    ///     </para>
    /// </summary>
    public int InputPitchShiftMode
    {
        get => _inputPitchShiftMode;
        set => SetPlayerInputPitchShiftMode(0, value);
    }

    private double _pan;

    public double Pan
    {
        get => _pan;
        set
        {
            _pan = value;
            var v = (float)Math.Clamp(value, -1.0, 1.0);
            try { _media.Source?.Pan = v; } catch { /* ignored */ }
            _stemPlayer.SetPan(v);
        }
    }

    private double _pitchShift;

    public double PitchShift
    {
        get => _pitchShift;
        set
        {
            _pitchShift = value;
            var v = (float)Math.Clamp(value, -24.0, 24.0);
            try { _media.Source?.PitchSemitones = v; } catch { /* ignored */ }
            // Stems share a single Rubber Band stretcher on the engine
            // so tempo/pitch are applied to their SUM (phase-coherent).
            _stemPlayer.SetGroupPitch(v);
        }
    }

    public double HighPassFreq
    {
        get => _mixer.HighPassFreq;
        set => _mixer.HighPassFreq = value;
    }

    public double HighPassQ
    {
        get => _mixer.HighPassQ;
        set => _mixer.HighPassQ = value;
    }

    public double LowPassFreq
    {
        get => _mixer.LowPassFreq;
        set => _mixer.LowPassFreq = value;
    }

    public double LowPassQ
    {
        get => _mixer.LowPassQ;
        set => _mixer.LowPassQ = value;
    }

    public double BandPassFreq
    {
        get => _mixer.BandPassFreq;
        set => _mixer.BandPassFreq = value;
    }

    public double BandPassQ
    {
        get => _mixer.BandPassQ;
        set => _mixer.BandPassQ = value;
    }

    // ---- Parametric EQ (ABI v29): the section and its engine writes are Equalizer/MasterBusEq.

    /// <summary>True whenever there is an engine at all. The exports are v29 and
    /// the wrapper's ABI check refuses to load an older DLL, so an engine that
    /// exists has them.</summary>
    public bool SupportsParametricEq => _host.Current != null;

    public void ApplyEq(Equalizer.EqSection section) => _eq.Apply(section, _host.Current);

    /// <summary>How many bands the ENGINE is running, or −1 when there is no engine running
    /// the EQ to ask (see <see cref="Equalizer.MasterBusEq.ActiveCount" />).</summary>
    public int EngineEqActiveCount => _eq.ActiveCount(_host.Current);

    /// <summary>The pre-EQ magnitude spectrum, or 0 bins when there is nothing to read
    /// (see <see cref="Equalizer.MasterBusEq.ReadSpectrum" />).</summary>
    public int ReadEqSpectrum(float[] destinationDb) => _eq.ReadSpectrum(_host.Current, destinationDb);

    // ----- engine lifecycle: create, replace, and the state each new engine gets back

    public Task InitializeAsync()
    {
        // Device enumeration is LAZY: a startup probe would
        // spin up a transient default engine and enumerate every
        // output/input (an ASIO scan costs several hundred ms) only to log
        // the counts — ApplyAudioConfiguration never consumes the results, it
        // opens the CONFIGURED device ids straight from RigConfig. Such a probe
        // would also create a hazard: JUCE's
        // default AudioIODeviceType would hold ASIO driver references from the scan
        // that make the real engine's ASIO open fail with "No such device".
        // No scan at startup ⇒ nothing to release ⇒ faster AND safer. The
        // Settings UI still enumerates on demand from the live engine
        // (EnsureAsioDevicesProbed / EnsureWasapiDevicesProbed / Get*Devices).
        return Task.Run(() =>
        {
            // Ensure the system MIDI mapper (winmm index -1) is live from t=0
            // even if no RigConfig has been applied yet. Otherwise the very
            // first chart trigger before settings round-trip would no-op into
            // NullMidiOutput.
            if (!_midiRoute.HasDevice && WinMMMidiOutput.IsSupported)
                _midiRoute.ApplyDevice(-1);
        });
    }

    public Task ShutdownAsync()
    {
        Dispose();
        return Task.CompletedTask;
    }

    private void EnsureEngine(JuceEngineConfig cfg)
    {
        if (_host.Current != null) return;
        ReplaceEngine(cfg);
    }

    internal void ReplaceEngine(JuceEngineConfig cfg)
    {
        const string taskId = "audio-engine-restart";
        _statusBar?.BeginTask(taskId, _localization["Progress_RestartingAudioEngine"], indeterminate: true);
        try
        {
            ReplaceEngineCore(cfg);
        }
        finally
        {
            _statusBar?.CompleteTask(taskId);
            // The editor's play-the-chart toggles go live (or say why not) on this.
            RaiseChartSynthAvailabilityChanged();
        }
    }

    // Same gate ApplyEngineConfig takes, so a full replace and an in-place
    // reconfigure can never overlap. Reentrant when we got here THROUGH
    // ApplyEngineConfig's fallback (Monitor, same thread).
    private void ReplaceEngineCore(JuceEngineConfig cfg) =>
        _host.RunConfigGated("Engine restart", () => ReplaceEngineConfigGated(cfg));

    private void ReplaceEngineConfigGated(JuceEngineConfig cfg)
    {
        // Serialize the engine swap against in-flight VST plugin work
        // (PluginHost.RunEngineSwap holds _vstGate for the whole body).
        // A media decode must finish before its engine is destroyed, and a
        // new load must not publish a source that the teardown then frees.
        _plugins.RunEngineSwap(() =>
        {
            lock (_media.LoadGate)
                lock (_stemPlayer.LoadGate) ReplaceEngineGated(cfg);
        });
    }

    private void ReplaceEngineGated(JuceEngineConfig cfg)
    {
        // Dispose has started: never build an engine we would then leak. A
        // watchdog recovery tick (or a settings apply) racing window close used
        // to walk straight through here and publish a fresh engine into _engine
        // AFTER DisposeCore destroyed the old one and nulled the field — nothing
        // disposes that one, so on ASIO the process exits still holding the
        // exclusive device. Checked here AND again around the publish below,
        // because the flag can be set at any point during the multi-second
        // teardown+rebuild in between.
        if (IsDisposing) return;
        // FreeLocked below clears the stem set, so the song and the whole stem mix are
        // snapshotted first and re-issued after the rebuild (MasterMediaPlayer.CaptureForRebuildLocked).
        Engine.MasterMediaPlayer.RebuildCapture mediaReload;
        lock (_gate) mediaReload = _media.CaptureForRebuildLocked();

        // Tear plugins down BEFORE we touch the engine, while it is still alive,
        // snapshotting what to load back (PluginHost.TearDownForEngineSwap). The
        // audio source stops first so processBlock() can't race plugin destructors.
        var pluginReload = _plugins.TearDownForEngineSwap(() =>
        {
            try { _media.Source?.Stop(); } catch { /* ignored */ }
        });

        // Held OUTSIDE the try so the catch can destroy an engine that was
        // created and then failed something later in the bring-up. Without it
        // the catch nulled `_engine` and walked away from a live native engine
        // that still OWNS THE DEVICE — and an ASIO device is typically
        // exclusive, so every later rebuild (including the watchdog's recovery)
        // then failed to reopen it for the rest of the process.
        JuceAudioEngine? createdEngine = null;
        JuceAudioEngine? outgoingEngine = null;
        // Three phases, and only the first and last hold _gate. Closing the
        // old device and opening the new one are driver calls: an ASIO open that
        // fails takes ~6.6 s per attempt, and the fallback walk makes two before
        // WASAPI. Done under _gate, every UI-thread member that reads it (volume,
        // the loaded path, the stem checks, Play/Pause/SeekTo) froze the window
        // for the whole walk: 13 s at startup with an interface half-back, and
        // again on every watchdog recovery attempt after an unplug. Nothing can
        // swap the engine meanwhile (the caller holds _engineConfigGate and
        // _vstGate), and _engine is null in between, which every member already
        // handles: it is null before the first init and after a failed one.
        try
        {
            lock (_media.OperationGate)
                lock (_gate)
                {
                    _media.FreeLocked();
                    // Plugins have been disposed above against the soon-to-be-destroyed engine.
                    pluginReload = _plugins.ForgetPluginsLocked(pluginReload);
                    if (_host.Current != null)
                    {
                        // Detach the DSP tone rig BEFORE the engine dies. The
                        // pedalboard writes to it from the UI thread; every call is
                        // pinned, so a knob turn during the dispose + rebuild below
                        // fails cleanly, but the rig must not keep aiming at the old
                        // engine for those hundreds of ms. Dispose() already does
                        // this; this path did not.
                        try { AttachDspChainsToEngine(null); } catch { /* ignored */ }
                        try { _rigMidi.CloseLocked(); } catch { /* engine disposal also owns MIDI children */ }
                        // Disposed below, UNLOCKED: closing a device is a driver call.
                        lock (_midiRoute.Gate)
                        {
                            _midiRoute.ResetForEngineLocked();
                            outgoingEngine = _host.TakeLocked();
                        }
                        // A new device's block size is news even when it happens to
                        // equal the outgoing one's — the subscribers have been shown
                        // nothing since the last report and the row must agree with
                        // the device that is actually open.
                        _bufferReporter.Forget();
                    }
                }

            try { outgoingEngine?.Dispose(); } catch { /* ignored */ }
            outgoingEngine = null;

            var engine = _host.CreateWithFallback(cfg, out var activeCfg)
                ?? throw new InvalidOperationException("Unable to create a JUCE audio engine with the requested configuration or fallbacks.");
            createdEngine = engine;
            lock (_gate)
            {
                // Re-check under the lock, immediately after the create: the
                // teardown above takes hundreds of ms and Dispose may have run
                // its whole DisposeCore in that window. Publishing now would
                // strand a live engine holding the device. Same shape as
                // SwapMasterSource's ReferenceEquals(_engine, engine) discard —
                // the throw is caught by the handler below, which disposes
                // createdEngine and clears _activeEngineConfig for us.
                if (IsDisposing)
                {
                    throw new ObjectDisposedException(nameof(JuceAudioPlaybackService),
                        "The audio service was disposed while the engine was being rebuilt; discarding it.");
                }

                _host.PublishLocked(engine, activeCfg);
                _rigMidi.RestoreLocked(engine);
                _rigMidi.RaiseStatusChanged();
                // Fresh device ⇒ allow one new 48 kHz-for-neural-amp attempt. If
                // the user (re)loads a NAM tone the chain re-adds namamp and the
                // NodesChanged handler re-requests 48 kHz against this device.
                _rateRequests.ForgetNeuralRateAttempt();
                // Point the in-house DSP tone rig at this engine's native chain
                // (0.16). A device change recreates the engine, so the native
                // chain is empty afterwards — reattaching resets the managed
                // mirror to match.
                _logger?.Info(AppLogCategory.Audio,
                    $"Attaching DSP tone rig to fresh engine. dspChain={(_dspChain?.GetType().Name ?? "<none>")}, engine=#{engine.InstanceId}.");
                // …and with it the per-player live-input routing, which is NOT in
                // _activeEngineConfig: a fresh engine is back to ONE rig with every
                // seat on its default channel, so without this a device change
                // mid-song silently ends the per-seat routing.
                // Every remaining piece of MASTER-BUS state follows it, each
                // individually guarded — see RegisterEngineStateReplays.
                _host.ReplayAll(engine);
                // The device may have refused the requested block size (a
                // fallback device, or an ASIO driver pinned from its own panel).
                // Tell the buffer row and the status bar what it settled on.
                ReportDeviceBufferFrames(engine);
                _logger?.Info(AppLogCategory.Audio,
                    $"JUCE engine started. Driver={activeCfg.PreferredDriver}, sr={engine.SampleRate}, buf={engine.BufferFrames}, output='{activeCfg.OutputDeviceId}', input='{activeCfg.InputDeviceId}'.");
            }
        }
        catch (Exception ex)
        {
            _logger?.Error(AppLogCategory.Audio,
                $"Failed to start JUCE engine (driver={cfg.PreferredDriver}, output='{cfg.OutputDeviceId}'). {ex.Message}", ex);
            lock (_gate)
            {
                _host.ClearLocked();
                // The rebuild failed, so the AttachEngine above never ran. Without
                // this the rig would keep whatever handle it last had, and a
                // failed rebuild is exactly the unplugged-interface case, where
                // the user then keeps poking a pedalboard wired to a dead engine.
                try { AttachDspChainsToEngine(null); } catch { /* ignored */ }
            }

            // A throw in the first phase can leave the outgoing engine undisposed.
            try { outgoingEngine?.Dispose(); } catch { /* ignored */ }
            // If we got far enough to CREATE an engine, it is still holding the
            // device. Dropping the reference does not close it: the native engine
            // outlives the managed wrapper's field, keeps the (typically
            // exclusive) ASIO device open, and every later attempt, the
            // watchdog's recovery included, then fails with "device busy". Destroy
            // it in the same order Dispose uses (rig detached first, above),
            // unlocked like the create.
            if (createdEngine != null)
            {
                try { createdEngine.Dispose(); }
                catch (Exception disposeEx)
                {
                    _logger?.Warning(AppLogCategory.Audio,
                        "Disposing the half-built engine also threw", disposeEx);
                }
            }
        }

        // Re-arm the sandbox bridge against the new engine (the child survives the swap).
        _plugins.RearmSandboxAfterEngineSwap();

        // Re-open the loaded song and its stems so playback survives device changes
        // (MasterMediaPlayer.ReplayAfterRebuild: the decode runs unlocked, only the publish is locked).
        RebuildReplayHook?.Invoke();
        if (_host.Current is { } reloadEngine) _media.ReplayAfterRebuild(mediaReload, reloadEngine);

        // Re-attach the instrument VSTi and drain the VST work queued while the
        // engine was being built (PluginHost.ReloadAfterEngineSwap).
        _plugins.ReloadAfterEngineSwap(pluginReload);
    }

    /// <summary>
    ///     Registers every piece of engine state this service owns with the host, which replays it onto
    ///     each freshly built engine — a new engine starts on the native defaults, so anything the user set
    ///     that is not part of <see cref="JuceEngineConfig" /> is gone unless it is listed here.
    ///     <para>
    ///         <b>Adding engine state means adding a line here.</b> The EQ and the per-seat input routing
    ///         both shipped without one and both vanished silently on the first device change. Enumerated
    ///         by <c>EngineRebuildStateReplayTests</c>: every <c>engine.Set*</c> the service calls anywhere
    ///         must be replayed by one of the two lists, or be exempt with a stated reason.
    ///     </para>
    /// </summary>
    private void RegisterEngineStateReplays()
    {
        // Per seat, re-asserted on every rebuild AND after an in-place device change.
        // The tone rigs and the live-input routing must travel together:
        // SetLiveInputBaseline and SetLiveInputOverride write engine state that is
        // NOT part of the active engine config, so a rebuild once left the chains
        // attached to a fresh engine that was back to ONE live-input rig with every
        // seat on its default channel, and ended the per-seat routing mid-song.
        _host.AddSeatState("DSP tone rigs", engine => AttachDspChainsToEngine(engine));
        // A re-amp take (ABI v37) is per-seat engine state too: a rebuilt engine
        // starts with every seat on its live input.
        _host.AddSeatState("re-amp takes", engine => _reampTakes.ReplayTakesTo(engine));
        // The chart synth (ABI v38) is per-seat engine state too: a rebuilt engine
        // starts with it off and its note table empty.
        _host.AddSeatState("chart synth", engine => _chartSynth.ReplayTo(engine));
        // The external process insert (ABI v47) is per-seat engine state too: a
        // REPLACED engine has none open (a reconfigured one keeps its own).
        _host.AddSeatState("external process inserts",
            engine => _externalInserts.ReplayTo(new ExternalInsert.JuceExternalInsertEngine(engine)));
        // The live-input routing itself: the seat count, channels, trims and
        // drop tune, re-asserted unless nothing left the engine's defaults.
        _host.AddSeatState("live-input routing", engine => _inputRouting.ReplayTo(engine));

        // Master bus, on every rebuild. Input, monitor and master gain: the mixer's one writer, shared with every live change.
        _host.AddMasterBusState("mixer gains", engine => _mixer.WriteGainsTo(engine));
        _host.AddMasterBusState("drop tuner", engine =>
        {
            engine.SetInputPitchShift((float)_inputPitchShiftSemitones);
            engine.SetInputPitchShiftMode((JuceDropTuneMode)_inputPitchShiftMode);
        });
        _host.AddMasterBusState("instrument gain", engine => engine.SetInstrumentGain(_plugins.ClampedInstrumentGain));
        _host.AddMasterBusState("master filters", engine => _mixer.WriteFiltersTo(engine));
        // ABI v29: the six-band EQ is master-bus state too, so it belongs in this
        // replay for exactly the reason the three filters above do — a device
        // change otherwise silently drops it and the user hears their EQ vanish
        // when they switch interfaces.
        _host.AddMasterBusState("parametric EQ", engine =>
        {
            if (_eq.Section is { } eq) Equalizer.MasterBusEq.PushEqTo(engine, eq, _logger);
        });
        // ABI v34, default-OFF native-side since v35: the master-bus limiter is
        // master-bus state and a fresh engine is UNLIMITED until this runs.
        // Without it a device change / NAM 48 kHz request / watchdog recovery
        // silently hands the driver AND the float streaming mirror an unbounded
        // sum for the rest of the session, with nothing on screen saying so —
        // exactly the argument the EQ above makes.
        _host.AddMasterBusState("master limiter", engine =>
        {
            var limiter = _masterBus.Effective;
            engine.SetMasterLimiter(limiter.Enabled, limiter.CeilingDb, limiter.ReleaseMs);
            // The look-ahead delay line is only in the path while the stage is
            // on, so OutputLatencySamples moves with it; the cache keys on the
            // engine REFERENCE and this is a fresh one, but dropping it is free
            // and keeps the rule in one place.
            _latencyCache.Invalidate();
        });
        _host.AddMasterBusState("click levels", engine => _clicks.PushTo(engine));
        // Or every device change drops the stream feed.
        _host.AddMasterBusState("streaming mirror", engine =>
        {
            if (_masterBus.MirrorDeviceName is { Length: > 0 } mirror) engine.SetMirrorDevice(mirror);
        });
        // Rocksmith's own amp chains. The native table is process-wide
        // and survives the rebuild, but the tables may have been published before
        // any engine existed (nothing was handed over then), so every build hands
        // them over; an identical table is a no-op on both sides.
        _host.AddMasterBusState("Rocksmith amp chains", _ => _rsAmpTable.Push(RsGameTables.Process, "engine built"));
    }

    // ── Per-player rigs (ABI v28) ──────────────────────────────────────────────

    /// <summary>
    ///     Points EVERY seat's tone rig at <paramref name="engine" />, or
    ///     detaches them all with <see cref="nint.Zero" />.
    ///     <para>
    ///         The DETACH ordering rule is unchanged and still load-bearing:
    ///         detach BEFORE destroying an engine, always. <c>AttachEngine</c>
    ///         writes the handle under each chain's own gate, which is the only
    ///         reason the detach is a real barrier against a knob drag already
    ///         inside <c>dca_engine_dsp_set_param</c>. What v28 adds is that
    ///         there are now up to four such handles to clear, not one — a seat
    ///         left attached to a freed engine is exactly the use-after-free the
    ///         rule exists to prevent.
    ///     </para>
    /// </summary>
    private void AttachDspChainsToEngine(JuceAudioEngine? engine)
    {
        // The ENGINE OBJECT, not just its handle: that is what lets the rig go
        // through JuceDspChain, which pins the handle across every call. Detach
        // is still `null`, and still has to happen BEFORE the engine is
        // destroyed — the pinning narrows the window, it does not remove the
        // rule, because a chain op that has not started yet is not pinning
        // anything.
        if (_dspChains != null) _dspChains.AttachEngineToAll(engine);
        else _dspChain?.AttachEngine(engine);
    }

    // ----- the config apply (RigConfig -> engine) and the in-place reconfigure

    public void ApplyAudioConfiguration(RigConfig config)
        => ApplyAudioConfiguration(config, forceEngineReplace: false, reuseRememberedChannelCounts: false);

    /// <summary>
    /// Core apply path. <paramref name="forceEngineReplace"/> is used by the
    /// device watchdog when recovering from a lost device: the in-place
    /// reconfigure path can silently "succeed" against a dead device (JUCE
    /// sees no setup delta), so recovery always tears the engine down and
    /// rebuilds it from scratch.
    /// </summary>
    private void ApplyAudioConfiguration(RigConfig config, bool forceEngineReplace, bool reuseRememberedChannelCounts)
    {
        // Nothing may open a device once dispose has started — not a settings
        // apply racing window close, not the watchdog's recovery. The deeper
        // guards in ReplaceEngineGated are the backstop; this is the cheap one
        // that also keeps _watchdogConfig from being re-armed on the way out.
        if (IsDisposing) return;
        // Let the watchdog know a (manual or recovery) restart is in flight
        // so its probe timer never fights a settings-dialog apply.
        _watchdog.BeginConfigApply();
        try
        {
            ApplyAudioConfigurationCore(config, forceEngineReplace, reuseRememberedChannelCounts);
        }
        finally
        {
            // A manual apply supersedes whatever the watchdog thought it knew.
            _watchdog.EndConfigApply(config, manualApply: !forceEngineReplace);
        }
    }

    private void ApplyAudioConfigurationCore(RigConfig config, bool forceEngineReplace, bool reuseRememberedChannelCounts)
    {
        // Out-of-process VST hosting toggle FIRST: the engine bring-up below
        // drains any queued plugin loads (startup restore), and those must
        // already route to the sandbox when the flag is on — otherwise the
        // very first startup pays for an in-proc load that the mode switch
        // immediately tears down and repeats out-of-process.
        _plugins.ApplySandboxMode(config.OutOfProcessVst);

        // NOT the chart synth's instruments: they follow the player
        // profile (and a playing song tone's override), set by DotCharter.Services'
        // ChartSynthInstrumentCoordinator. Reading the config here would put the
        // app-wide value back on every settings apply and watchdog rebuild; the
        // service's own request is what the per-player attach replays.

        // …and the process priority the "Process priority" row promises. This is
        // the row's ONLY consumer: the flag is loaded, saved and
        // compared for routing changes by AudioSettingsViewModel and read by
        // nothing else, so a switch that ships ON by default and advertises
        // "helps avoid glitches / dropouts" would otherwise do nothing whatsoever. It lives here
        // for the reason the seat baseline does — startup, every settings apply and
        // the watchdog's recovery rebuild all reach this one method.
        _devices.ApplyProcessPriority(config.EnableHighProcessPriority);

        // The device side (ASIO pairing, channel counts, WASAPI mode labels) is
        // AudioDeviceCatalog's; inputCount is the input device's channel count.
        var cfg = _devices.BuildEngineConfig(config, reuseRememberedChannelCounts, out var inputCount);

        if (forceEngineReplace) ReplaceEngine(cfg);
        else ApplyEngineConfig(cfg);

        // How the OPEN input channels are shared out between live seats — the
        // resting per-player routing, derived from the same three config fields
        // the InputChannels/InputChannelMask above are. It lives here so every
        // producer of an engine config reaches it: startup, a settings apply and
        // the watchdog's recovery rebuild. A single run-scoped writer of the seat count would leave the engine,
        // outside that run, on its
        // single-seat stereo fill with one guitar in each ear.
        // An override in flight is NOT disturbed: the baseline is recorded under
        // it and taken up when it ends.
        _inputRouting.SetLiveInputBaseline(LiveInputSeatLayout.FromInputConfig(config, inputCount));

        // Push user-tunable audio/MIDI offsets into the running engine so the
        // position interpolator + MIDI scheduler can apply them right away.
        _transport.AudioDelayMs = config.AudioDelayMs;
        MidiOffsetMs = config.MidiDelayMs;

        // Drop-tune pedal engine selection: an atomic engine-side swap, no
        // device restart involved. Applied here so both startup (the initial
        // ApplyAudioConfiguration) and settings changes push it through.
        // 0 = Tight (10 ms lag ceiling), 1 = Balanced (20 ms), 2 = Smooth (35 ms).
        // Unknown/legacy values ("rubberband", "timedomain") land on Balanced.
        // Shared with the settings UI so the live push and this after-restart read
        // can never disagree again — they did, and Smooth was unreachable live.
        InputPitchShiftMode = DropTunerEngineMap.FromConfigString(config.DropTunerEngine);

        // Apply / clear the streaming mirror against the (possibly new) engine.
        _masterBus.MirrorDeviceName = EngineConfigPolicy.ResolveMirrorDeviceName(config);
        _masterBus.ApplyMirrorDevice();

        // …and the master-bus ceiling: the engine ships the limiter OFF (ABI v35),
        // so unless the app opts in here nothing bounds the summed output, and the
        // FLOAT mirror above would carry samples past ±1.0 into OBS / Discord.
        _masterBus.Limiter = Engine.MasterLimiterSetting.FromConfig(config);
        _masterBus.ApplyMasterLimiter();

        // (Re)open the configured MIDI output device.
        _midiRoute.ApplyDevice(_midiRoute.ResolveDeviceIndex(config));
    }

    /// <summary>Push a master-bus limiter setting at the running engine and keep it for
    /// the rebuild replay (see <see cref="Engine.MasterBusOutputs.ApplyMasterLimiter" />
    /// for why the latency cache is dropped with it).</summary>
    public void SetMasterLimiter(Engine.MasterLimiterSetting setting)
    {
        _masterBus.Limiter = setting;
        _masterBus.ApplyMasterLimiter();
    }

    /// <summary>Replace the user's limiter until cleared with null; kept for the rebuild replay.</summary>
    public void SetMasterLimiterOverride(Engine.MasterLimiterSetting? setting) => _masterBus.SetOverride(setting);

    /// <summary>The limiter's recent deepest gain reduction (positive dB); 0 with no engine.</summary>
    public float MasterLimiterReductionDb => _masterBus.ReductionDb;

    /// <summary>
    /// Apply an incoming engine config. Tries the lightweight in-place
    /// reconfigure path first (just changes sample rate / buffer size /
    /// device name on the existing AudioDeviceManager — preserves loaded
    /// VSTs, transport sources, mixer state). Falls back to a full
    /// ReplaceEngine cycle when the driver type, channel layout or channel
    /// mask actually changes, or when the running ABI is too old for the
    /// reconfigure export.
    ///
    /// <paramref name="allowReplaceFallback"/> = false makes a failed in-place
    /// reconfigure a logged no-op instead. The 48 kHz-for-neural-amp request
    /// needs that: it is a best-effort optimisation the user never asked for,
    /// and it must never cost them a full engine teardown.
    /// </summary>
    private void ApplyEngineConfig(JuceEngineConfig cfg, bool allowReplaceFallback = true)
    {
        // Serialized against every other engine-config change — the settings
        // dialog's apply, the watchdog's recovery rebuild, and the NAM 48 kHz
        // request can all arrive on different threads. Unserialized, two of them
        // could be inside engine.Reconfigure at once and both write
        // _activeEngineConfig (last writer wins); if the LOSER's config is the
        // one that actually took, _activeEngineConfig does not describe the
        // open device — which then feeds CanReconfigureInPlace and the
        // watchdog's EngineOnDesiredDevice probe, so a spurious "not on the
        // desired device" can trigger a recovery rebuild. Worse, a settings
        // apply could be inside Reconfigure while ReplaceEngineGated disposes
        // the very engine it is reconfiguring.
        //
        // Deliberately NOT _gate: that must not be held across the reconfigure
        // (see the media-open rule). Monitor, not a semaphore, because
        // a failed in-place reconfigure falls through to ReplaceEngine -> ReplaceEngineCore,
        // which takes the same gate — same-thread reentrancy has to be free.
        // Bounded like the _vstGate wait for the same reason: a wedged device
        // change must not brick the next one forever.
        _host.RunConfigGated("Engine reconfigure", () =>
        {
            if (!_host.TryReconfigureInPlace(cfg, allowReplaceFallback, AfterDeviceChangedInPlace)) ReplaceEngine(cfg);
        });
    }

    // The same engine handle now runs a reopened device (a reconfigure, or the
    // watchdog's reopen after a replug): refresh what followed the old one.
    private void AfterDeviceChangedInPlace(JuceAudioEngine engine)
    {
        // The cached output latency is for the old device.
        _latencyCache.Invalidate();
        // The driver may not have honoured the requested block size (Focusrite
        // ASIO is pinned from its own panel): report what it negotiated.
        ReportDeviceBufferFrames(engine);
        // Re-assert the rig attachment (idempotent for the same handle). The
        // per-player input routing rides along: the seat channels are not part
        // of the device setup the reopen re-applies.
        _host.ReplaySeatState(engine);
        // The VSTi re-reports its latency and the sandbox child re-prepares.
        _plugins.AfterDeviceChangedInPlace(engine);
    }
}
