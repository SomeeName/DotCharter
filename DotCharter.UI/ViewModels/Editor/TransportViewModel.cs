// TransportViewModel: the editor transport's bindings over its collaborators - play/pause/stop/seek, grid snap, the A/B loop + audition, the chart synth switch, the Mixer, the popovers and the VST surface.
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using CommunityToolkit.Mvvm.Input;
using DotCharter.Services.Audio.ChartSynth;
using DotCharter.Tone.Audio.ChartSynth;
using DotCharter.Tone.Diagnostics;
using DotCharter.Tone.UI.ViewModels.Editor;
using DotCharter.Tone.UI.ViewModels.PlayMode;
using DotCharter.Tone.UI.ViewModels.Shell;
using DotCharter.Services.Audio.Coordination;
using DotCharter.UI.Constants;
using DotCharter.UI.Controls;
using DotCharter.UI.Input;
using ProjectState = DotCharter.Services.State.ProjectState;

namespace DotCharter.UI.ViewModels.Editor;

// It is also the app's ONE `IGuitarMonitorMixer` (0.56): the chart editor's tone
// preview has to be able to tell whether the guitar can actually be heard, and
// to put back exactly what it changed.
public partial class TransportViewModel : ViewModelBase, IEditorTransport, IGuitarMonitorMixer, DotCharter.Presentation.Screens.PlayMode.IRunTransport, DotCharter.Presentation.Screens.PlayMode.IRunPlayback
{
    private readonly IAudioPlaybackService _audioService;
    private readonly IConfigurationService _configService;
    private readonly IUiDispatcher _ui;
    private readonly IAppLogger? _logger;
    private readonly ProjectState _projectState;
    private readonly TransportGainStage _gainStage;
    private readonly DropTunePedals _dropTune;
    private readonly VstSelectionStore _vstStore;
    private readonly GuitarVstChainController _vstChain;
    private readonly ChartSoundSettings _chartSound;

    [ObservableProperty] private double _bandPassFreq = 20;
    [ObservableProperty] private double _bandPassQ = 0.707;

    [ObservableProperty] private double _bpm = 120.0;
    [ObservableProperty] private bool _clapsEnabled;

    [ObservableProperty] private int _gridDivisor = 4;

    /// <summary>The toolbar picker's rows — the historical divisor ladder with
    /// honest beat-fraction labels (see <see cref="GridSnapOption" />).
    /// <see cref="GridDivisor" /> stays the stored value.</summary>
    public static IReadOnlyList<GridSnapOption> GridSnapOptions { get; } =
        new[] { 4, 8, 12, 16, 24, 32, 48, 64, 96 }.Select(GridSnapOption.For).ToArray();

    /// <summary>ComboBox-facing projection of <see cref="GridDivisor" /> — a
    /// divisor from outside the ladder (config drift, tests) still renders as
    /// its own honest label instead of an empty selection.</summary>
    public GridSnapOption SelectedGridSnapOption
    {
        get => GridSnapOptions.FirstOrDefault(o => o.Divisor == GridDivisor)
               ?? GridSnapOption.For(GridDivisor);
        set
        {
            if (value is not null) GridDivisor = value.Divisor;
        }
    }

    partial void OnGridDivisorChanged(int value)
    {
        _ = value;
        OnPropertyChanged(nameof(SelectedGridSnapOption));
    }
    [ObservableProperty] private ObservableCollection<VstPluginInfo> _availableVstPlugins = [];
    [ObservableProperty] private VstPluginInfo? _addGuitarVstSelection;

    [ObservableProperty] private double _highPassFreq = 20;
    [ObservableProperty] private double _highPassQ = 0.707;
    private double _inputVolume;
    [ObservableProperty] private bool _instrumentVstGuiOpen;
    // Mirrors IAudioPlaybackService.IsInstrumentVstLoading. UI uses this to
    // disable the "Open editor" toggle and show a "Loading…" hint while
    // big amp sims (BIAS FX, Ample Guitar, …) take 20+ seconds to scan
    // their sample libraries on first attach.
    [ObservableProperty] private bool _isInstrumentVstLoading;
    // True once a plugin handle is live and the editor toggle is meaningful.
    [ObservableProperty] private bool _isInstrumentVstReady;
    [ObservableProperty] private ObservableCollection<VstPluginInfo> _instrumentVstPlugins = [];
    [ObservableProperty] private bool _isInputMuted;
    [ObservableProperty] private bool _isInputSoloed;

    // Mute & Solo States
    [ObservableProperty] private bool _isMasterMuted;
    [ObservableProperty] private bool _isMidiMuted;
    [ObservableProperty] private bool _isMidiSoloed;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PlayPauseLabel))]
    [NotifyPropertyChangedFor(nameof(PlayPauseTip))]
    private bool _isPlaying;

    /// <summary>The toolbar's ONE Play/Pause button: the verb its press performs (its accessible name).</summary>
    public string PlayPauseLabel => Loc(IsPlaying ? "Toolbar_Pause" : "Toolbar_Play");

    /// <summary>The tooltip's format string for the same button; the live chord is its argument.</summary>
    public string PlayPauseTip => Loc(IsPlaying ? "Toolbar_Pause_Hint" : "Toolbar_Play_Hint");

    [ObservableProperty] private double _lowPassFreq = 20000;
    [ObservableProperty] private double _lowPassQ = 0.707;
    [ObservableProperty] private bool _metronomeEnabled;

    /// <summary>Runtime gate for the Play Mode gameplay metronome (persisted as
    /// <c>AppConfig.GameplayMetronomeEnabled</c>, armed by the Play Mode shell
    /// for the duration of a run). ORed with <see cref="MetronomeEnabled"/> in
    /// <c>AudioPlaybackCoordinator</c> so gameplay ticks without touching the
    /// editor's toolbar toggle. Not bound — read on the audio timer thread.</summary>
    public bool GameplayMetronomeActive { get; set; }

    /// <summary>Claps armed for a Play Mode run (a click on every charted note).
    /// Separate from the editor's <see cref="ClapsEnabled"/> toolbar toggle so a
    /// run cannot leave the editor's toggle flipped, and vice versa.</summary>
    public bool GameplayClapsActive { get; set; }

    [ObservableProperty] private bool _midiEnabled;

    [ObservableProperty] private ObservableCollection<string> _midiInstruments = [];
    private double _midiVolume;
    private double _midiOffsetMs;
    private double _monitorVolume;
    private double _songVolume;
    [ObservableProperty] private bool _isSongMuted;
    [ObservableProperty] private bool _isSongSoloed;

    [ObservableProperty] private double _pan;
    [ObservableProperty] private double _pitchShift;
    private double _playbackSpeed;
    [ObservableProperty] private VstPluginInfo? _selectedInstrumentVst;
    [ObservableProperty] private int _selectedMidiInstrumentIndex;
    [ObservableProperty] private string? _selectedMidiInstrumentName;

    private double _volume;
    [ObservableProperty] private bool _vstEnabled;

    private bool _hasEverLoadedInstrumentVst;
    private bool _suppressInstrumentEditorToggle;

    /// <summary>The editor's A/B loop + selection audition. Null in the
    /// headless/minimal view-model constructions (the same shape as
    /// <see cref="_ui" />/<see cref="_logger" /> here and the optional stores on
    /// <c>LivePlayViewModel</c>); every loop command reports
    /// <c>CanExecute == false</c> without it, so the toolbar control disables
    /// rather than doing nothing.</summary>
    private readonly DotCharter.Services.Editing.Playback.IEditorLoopService? _loop;

    public TransportViewModel(
        IAudioPlaybackService audioService,
        ProjectState projectState,
        IConfigurationService configService,
        DotCharter.Localization.ILocalizationService localization,
        IUiDispatcher? ui = null,
        IAppLogger? logger = null,
        DotCharter.Services.Editing.Playback.IEditorLoopService? loop = null,
        DotCharter.Services.Audio.ChartSynth.ChartSynthInstrumentCoordinator? chartSynthInstruments = null, RocksmithMixState? rocksmithMix = null)
    {
        _localization = localization;
        _audioService = audioService;
        InputMeter = new TransportInputMeter(audioService, localization);
        ClickVolumes = new ClickVolumesViewModel(audioService, configService);
        _projectState = projectState;
        _configService = configService;
        // The Rocksmith mix replaces the user's mix at the gain stage (never their stored levels) and re-applies on a change.
        RocksmithMix = new(rocksmithMix ?? new RocksmithMixState(configService, projectState, audioService), localization, ApplyVolumes);
        _gainStage = new TransportGainStage(audioService, RocksmithMix.State);
        _chartSound = new ChartSoundSettings(configService);
        _vstStore = new VstSelectionStore(configService);
        _vstChain = new GuitarVstChainController(audioService, _vstStore.SaveChain, PluginDisplayName);
        _sessionMemory = new EditorSessionMemory(configService);
        _ui = ui ?? new Tone.UI.Platform.AvaloniaUiDispatcher();
        // Null coordinator in a test transport built without one: the pickers then
        // write the service directly and nothing is saved.
        ChartSynthInstrument = new Inspector.ChartSynthInstrumentViewModel(ChartSynth, chartSynthInstruments,
            _localization, _ui);
        ChartSynthInstrument.Refreshed += OnChartSynthInstrumentRefreshed;
        _logger = logger;
        _loop = loop;

        _volume = _audioService.Volume;
        _songVolume = _audioService.SongVolume;
        _inputVolume = _audioService.InputVolume;
        _midiVolume = _audioService.VstInstrumentVolume;
        _monitorVolume = _audioService.MonitorVolume;
        _playbackSpeed = _audioService.PlaybackSpeed;
        _midiOffsetMs = _audioService.MidiOffsetMs;

        // Drop-tune pedal: DropTunePedals restores the persisted shift and pushes it
        // into the engine (seat 0 only, ABI v31 — see InputPitchShiftSemis).
        _dropTune = new DropTunePedals(_audioService, _configService);

        // The inspector's six-band EQ (ABI v29). Constructed here rather than in
        // the view so it survives a float/redock of the Mixer tab — an inspector
        // VIEW is thrown away and rebuilt on every one of those, and an EQ that
        // reset each time would be a control that lies about being persistent.
        Eq = new Inspector.EqModuleViewModel(_audioService, _localization);

        var noneVst = new VstPluginInfo { Name = _localization["Inspector_None"], PluginPath = "" };
        AvailableVstPlugins.Add(noneVst);
        InstrumentVstPlugins.Add(noneVst);
        SelectedInstrumentVst = InstrumentVstPlugins[0];

        foreach (var patch in GeneralMidiPatches.Names) MidiInstruments.Add(patch);
        SelectedMidiInstrumentIndex = 27;
        SelectedMidiInstrumentName = GeneralMidiPatches.Names[27];

        // Fire-and-forget, so the body MUST NOT throw: an unobserved exception here
        // (a stale VST3 folder ⇒ UnauthorizedAccessException / DirectoryNotFoundException)
        // would leave the plugin dropdowns empty and the saved chain unrestored
        // for the whole session, with zero diagnostics.
        VstStartupTask = Task.Run(() =>
        {
            try
            {
                ScanAndRestoreVstSelections();
            }
            catch (Exception ex)
            {
                // Warning (not Error): the app is fully usable without VSTs. It
                // still surfaces in the status bar's message list.
                _logger?.Warning(AppLogCategory.Audio,
                    "Scanning VST plugins / restoring the saved chain failed; the plugin lists stay empty " +
                    "for this session. Check the VST3 folders in Settings → Audio.", ex);
            }
        });

        // React to native-side VST load completion so the UI can disable
        // the editor / FX-chain controls until the plugin is actually
        // ready, and re-enable them the moment it attaches.
        _audioService.InstrumentVstLoadChanged += OnAudioInstrumentVstLoadChanged;
        _audioService.GuitarVstSlotLoadChanged += OnAudioGuitarVstSlotLoadChanged;
        // Native X-button closes must clear the bound editor toggles, or the
        // next click toggles the wrong way ("editor won't reopen").
        _audioService.GuitarVstSlotEditorClosed += OnAudioGuitarVstSlotEditorClosed;
        _audioService.InstrumentVstEditorClosed += OnAudioInstrumentVstEditorClosed;

        // An engine (re)build — startup's lazy open, a device change, a failed
        // rebuild — moves whether the chart can sound at all.
        ChartSynth?.ChartSynthAvailabilityChanged += (_, _) => _ui.Post(RefreshChartSynthAvailability);

        SoundRouting.Restore();
        _sessionMemory.Restore(this);
        _sessionRestored = true;
    }

    private readonly EditorSessionMemory _sessionMemory;
    private readonly bool _sessionRestored;

    protected override void OnPropertyChanged(System.ComponentModel.PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (_sessionRestored && EditorSessionMemory.Remembers(e.PropertyName)) _sessionMemory.Persist(this);
    }

    public (bool On, bool Rocksmith) SavedTonePreview => _sessionMemory.SavedTonePreview;

    public void RememberTonePreview(bool on, bool rocksmith) => _sessionMemory.RememberTonePreview(on, rocksmith);

    /// <summary>Test seam: the startup VST scan/restore worker. Never faults (the
    /// body catches + logs); production code fires and forgets it.</summary>
    internal Task VstStartupTask { get; }

    /// <summary>The startup VST worker (background thread): scan, push the persisted
    /// selections into the engine, then hand the plugin lists to the UI thread.</summary>
    private void ScanAndRestoreVstSelections()
    {
        var plugins = _audioService.ScanVstPlugins();
        // VST3-only host. VST2 plugins are not scanned
        // or hosted; the chain and instrument dropdowns accept .vst3 only.
        //
        // We deliberately do NOT probe each plugin to determine whether it
        // is an instrument vs effect: that would require instantiating the
        // plugin on a thread-pool (MTA) worker, which corrupts COM
        // apartment state for plugins like BIAS FX and Helix Native and
        // makes their editor open as a frozen white window when later
        // loaded on the proper STA thread. Instrument-only filtering is
        // tracked separately and will be implemented via STA-serialised
        // probes with a persistent cache.

        // Push the persisted selections to the audio service straight from
        // this worker. The service queues both requests while the engine is
        // still being built (ReplaceEngine drains them the moment it is
        // up), so the multi-second native plugin loads start as early as
        // possible instead of waiting for the UI thread to finish
        // inflating MainWindow and run the restore continuation below.
        var (savedChain, savedInstrumentPath) = _vstStore.Load();
        // Only a path the scanner reported is handed to the engine. The chain comes out
        // of a settings file, and "the path exists" is not a reason to load native code
        // from it: a restored backup or a copied config could name a plug-in anywhere.
        // The rest stay in the chain as slots that say they are not loaded.
        var loadable = savedChain.Where(e => VstSelectionStore.IsScannedPlugin(plugins, e.PluginPath)).ToList();
        if (loadable.Count > 0)
            _audioService.SetGuitarVstChain(loadable);
        var instrumentKnown = savedInstrumentPath != null && plugins.Any(p =>
            string.Equals(p.PluginPath, savedInstrumentPath, StringComparison.OrdinalIgnoreCase));
        if (instrumentKnown)
            _audioService.LoadInstrumentVst(savedInstrumentPath!, openEditorAfterLoad: false);

        _ = _ui.InvokeAsync(() =>
        {
            foreach (var p in VstSelectionStore.Vst3Only(plugins))
            {
                AvailableVstPlugins.Add(p);
                InstrumentVstPlugins.Add(p);
            }

            RestoreLastVstSelections(savedChain, loadable, instrumentKnown ? savedInstrumentPath : null);
            _vstStore.RestoreComplete = true;
        });
    }

    partial void OnSelectedMidiInstrumentIndexChanged(int value)
    {
        if (value >= 0 && value < 128) _audioService.SetMidiInstrument(value);
    }

    partial void OnSelectedMidiInstrumentNameChanged(string? value)
    {
        if (string.IsNullOrEmpty(value)) return;
        var index = GeneralMidiPatches.IndexOf(value);
        if (index >= 0)
        {
            SelectedMidiInstrumentIndex = index;
            _audioService.SetMidiInstrument(index);
        }
    }

    /// <summary>
    /// Compensates for the MIDI synth's output latency: a positive value
    /// fires NoteOns this many milliseconds ahead of the audio playhead so
    /// the synth's delayed sound lines up with the song. Persisted on the
    /// app config so the user only has to dial it in once per device.
    /// Surfaced from the mixer so users can adjust it without diving into
    /// the audio settings tab.
    /// </summary>
    public double MidiOffsetMs
    {
        get => _midiOffsetMs;
        set
        {
            var clamped = ChartSoundSettings.ClampMidiOffset(value);
            if (Math.Abs(clamped - _midiOffsetMs) < 0.001) return;
            _midiOffsetMs = clamped;
            _audioService.MidiOffsetMs = clamped;
            _chartSound.SaveMidiOffset(clamped);
            OnPropertyChanged();
        }
    }

    public void SeekTo(double timeMs) => _audioService.SeekTo(timeMs);

    /// <summary>Plays one metronome click immediately (used by the gameplay
    /// count-in pre-roll). <paramref name="accent"/> marks a measure downbeat.
    /// Reuses the native click via the same path as the playback metronome.</summary>
    public void PlayMetronomeClick(bool accent) => _audioService.PlayMetronomeTick(accent);

    /// <summary>Raised after every accepted Play, including Space and count-in completion.</summary>
    public event Action? PlaybackStarted;

    [RelayCommand]
    private void Play()
    {
        if (_projectState.TotalAudioLengthMs <= 0) return;
        _audioService.Play();
        if (_audioService.IsPlaying) PlaybackStarted?.Invoke();
        IsPlaying = true;
        // Starting playback re-locks the decoupled viewport onto the
        // playhead (0.16 6.6) — Play means "watch it play".
        _projectState.TimelineFollowsPlayhead = true;
    }

    /// <summary>
    ///     Pauses where the playhead was DRAWN at the key press, not where the
    ///     song is being heard: the drawn playhead leads the audio by the renderers'
    ///     visual lead, and the heard position (or the ≤60 Hz coalesced UI value,
    ///     older still) would draw the paused playhead behind it. The engine parks there,
    ///     so the paused playhead, a position tick still in flight and the next Play
    ///     all agree on it.
    /// </summary>
    [RelayCommand]
    private void Pause()
    {
        if (_audioService.IsPlaying)
        {
            var parkMs = TimelineViewMath.ResolvePausePlayheadMs(_audioService.CurrentTimeMs,
                _projectState.TimelineRenderedAnchorMs, _audioService.AudibleSpanMs(VisualLeadTiming.EffectiveLeadMs),
                _audioService.PlaybackSpeed);
            _audioService.PauseAt(parkMs);
            _projectState.CurrentTimeMs = parkMs;
        }
        else
        {
            _audioService.Pause();
        }

        IsPlaying = false;
    }

    void IEditorTransport.Pause() => PauseCommand.Execute(null);

    [RelayCommand]
    private void Stop()
    {
        _audioService.Stop();
        IsPlaying = false;
        _projectState.CurrentTimeMs = 0;
        // An audition is a ONE-SHOT pass that disarms itself when it REACHES its
        // end. Stopping mid-pass means it never will, and the flag left behind
        // turned the next ordinary Play into a loop that ran to the audition's
        // end and paused — with nothing on screen saying why.
        _loop?.EndAudition();
    }

    /// <summary>
    ///     ONE play/pause door, and it asks the ENGINE which way it goes.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         The keybind and the command palette must not branch on
    ///         <see cref="IsPlaying" /> — this view model's own cached copy — and
    ///         write the other half. That copy is only ever written by the three
    ///         commands above, so it does not survive the engine stopping ITSELF:
    ///         <c>JuceAudioPlaybackService</c>'s position tick pauses the
    ///         transport when the playhead reaches the end of the audio, and
    ///         nothing tells this view model. The flag then still said "playing",
    ///         so the first Space after a song ended executed <c>Pause</c> — into
    ///         an already-paused engine — and the user had to press it twice.
    ///     </para>
    ///     <para>
    ///         Reading <see cref="IPlaybackTransport.IsPlaying" /> makes the
    ///         decision from the only state that cannot go stale, and re-syncs
    ///         the bound flag on the way past. Same reason
    ///         <see cref="SyncPlayingStateFromEngine" /> exists for the playback
    ///         publish.
    ///     </para>
    /// </remarks>
    [RelayCommand]
    private void TogglePlayPause()
    {
        if (_audioService.IsPlaying) PauseCommand.Execute(null);
        else PlayCommand.Execute(null);
    }

    /// <summary>
    ///     Mirrors the engine's transport state onto the bound
    ///     <see cref="IsPlaying" /> flag. Call from the UI thread only — it is a
    ///     bound property.
    /// </summary>
    /// <remarks>
    ///     A stale <c>true</c> is not only a wrong glyph: <c>ChartRenderer</c> and
    ///     <c>Preview3DRenderDriver</c> both gate their CONTINUOUS render loop on
    ///     <c>audioService.IsPlaying || Transport.IsPlaying</c>, so a song that
    ///     ran to its end left both surfaces redrawing every frame for the rest of
    ///     the session — until the user pressed play/pause again.
    /// </remarks>
    public void SyncPlayingStateFromEngine()
    {
        var playing = _audioService.IsPlaying;
        if (IsPlaying != playing) IsPlaying = playing;
    }

    // === The editor loop region (v0.35, editing rework stage 3) ==============
    //
    // These MARK a position the user picked, so they read the LATENCY-COMPENSATED
    // ProjectState.CurrentTimeMs — the playhead that is drawn and heard. That is
    // the other side of the audio rule: never SCHEDULE against the compensated
    // playhead (the wrap itself aims at RawPlayheadMs, see AudioPlaybackCoordinator),
    // but a point the user is pointing at IS the compensated one, and marking on
    // the raw axis would land the punch one output latency past the playhead they
    // were looking at.

    private bool CanUseLoop => _loop != null;

    /// <summary>Punch-in at the playhead.</summary>
    [RelayCommand(CanExecute = nameof(CanUseLoop))]
    private void SetLoopStart() => _loop?.SetStart(_projectState.CurrentTimeMs);

    /// <summary>Punch-out at the playhead; the loop turns on. Deliberately does
    /// NOT seek — an editor loop takes effect on the next pass instead of
    /// yanking a paused playhead away from what you were looking at.</summary>
    [RelayCommand(CanExecute = nameof(CanUseLoop))]
    private void SetLoopEnd() => _loop?.SetEnd(_projectState.CurrentTimeMs);

    /// <summary>Loop on/off, keeping the punched region.</summary>
    [RelayCommand(CanExecute = nameof(CanUseLoop))]
    private void ToggleLoop() => _loop?.Toggle();

    [RelayCommand(CanExecute = nameof(CanUseLoop))]
    private void ClearLoop() => _loop?.Clear();

    /// <summary>
    ///     Plays <paramref name="startMs" />–<paramref name="endMs" /> once through the same one-pass loop as
    /// <see cref="AuditionSelection" /> — the AI tone review's Audition, whose span is a tone's song
    ///     window rather than a selection. False (and nothing armed) when there is no loop service, the span
    ///     is too short, or there is no transport to play.
    /// </summary>
    public bool AuditionSpan(double startMs, double endMs)
    {
        if (_loop is null || !_loop.BeginAudition(startMs, endMs)) return false;
        SeekTo(startMs);
        _projectState.CurrentTimeMs = startMs;
        if (_audioService.IsPlaying) return true;

        PlayCommand.Execute(null);
        if (_audioService.IsPlaying) return true;
        _loop.EndAudition();
        return false;
    }

    /// <summary>
    ///     Plays the resolved edit target once — the per-selection audition,
    ///     heard through whatever sounding is on (the song, the metronome/claps,
    ///     and above all the existing MIDI/VSTi chart preview, which is what
    ///     makes it work on a chart whose audio is silent or muted). The pass
    ///     ends by seeking back to the start and pausing, so pressing the key
    ///     again replays the same span.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanUseLoop))]
    private void AuditionSelection()
    {
        if (_loop?.BeginAuditionOfTarget() is not { } seekTo) return;
        SeekTo(seekTo);
        _projectState.CurrentTimeMs = seekTo;
        if (_audioService.IsPlaying) return;

        PlayCommand.Execute(null);
        // Play REFUSES when there is no transport to run at all
        // (TotalAudioLengthMs <= 0 — a chart-only project whose silent-transport
        // fallback did not load). The audition was already armed by the line
        // above, and a one-shot only ends when its pass COMPLETES, so leaving it
        // armed handed the next real playback — after the user attached audio —
        // a loop nobody punched.
        if (!_audioService.IsPlaying) _loop.EndAudition();
    }

    // ==== the built-in chart synth (ABI v38/v40) - the play-the-chart switch, its tooltip, the instrument route and the sound routing

    // The built-in chart synth (ABI v38/v40) and the instrument route: the toggles and the
    // INSTRUMENT pickers, in the Mixer and Play Mode's Amp/FX panel (ChartSynthInstrumentView
    // over ChartSynthInstrument). The service is reached with an `as` cast, so the null
    // transport has no synth and shows everything disabled with its reason.
    internal IChartSynthEngine? ChartSynth => _audioService as IChartSynthEngine;

    // Labels for the instrument pickers and the EQ; a test transport without one shows resx KEYS.
    private readonly DotCharter.Localization.ILocalizationService _localization;

    /// <summary>The instrument pickers and the song-tone override, bound by
    /// <c>ChartSynthInstrumentView</c> in the Mixer and in Play Mode's Amp/FX panel.</summary>
    public Inspector.ChartSynthInstrumentViewModel ChartSynthInstrument { get; }

    /// <summary>The Mixer's routing card.</summary>
    public Inspector.ChartSoundRoutingViewModel SoundRouting => _soundRouting ??= new(this, _configService, _localization);

    private Inspector.ChartSoundRoutingViewModel? _soundRouting;

    /// <summary>
    ///     The audio service has a chart synth (false on the null transport). Not
    ///     "an engine is up": the service records the request and replays it onto
    ///     the engine when one starts, so the toggle is honest before that too.
    /// </summary>
    public bool IsChartSynthAvailable => ChartSynth != null;

    // ---- Play the chart: the one switch's availability --------------------

    /// <summary>
    ///     The chart can SOUND now: the service has a chart synth and an engine is
    ///     up to render it (or the VST instrument). The play-the-chart switch — the
    ///     toolbar toggle, the Mixer's checkbox, the keybind and the palette entry —
    ///     is disabled without it and says why (<see cref="ChartSynthToggleTip" />):
    ///     the service would keep the request, but nothing would play, so the switch
    ///     must not look live. An engine (re)build re-reads it.
    /// </summary>
    public bool CanPlayChart => ChartSynth is { IsChartSynthAvailable: true };

    /// <summary>No voice pack is installed, so the built-in voice plays its
    /// stand-in. Not a reason to disable the switch — it does sound — but the
    /// tooltip says so. False while the model table is still loading, and with a
    /// VST instrument loaded (that plays instead).</summary>
    public bool ChartSynthPlaysStandIn =>
        !PlaysInstrumentVst && ChartSynthInstrument.NoVoicePackInstalled;

    /// <summary>The toolbar toggle's tooltip: a format whose <c>{0}</c> is the live
    /// keybind — what the switch does, or why it cannot.</summary>
    public string ChartSynthToggleTip => Loc(ChartSoundSettings.ToggleTipKey(CanPlayChart, ChartSynthPlaysStandIn));

    /// <summary>Flips <see cref="MidiEnabled" /> — the one play-the-chart switch —
    /// for the keybind and the palette. Never while the chart cannot sound.</summary>
    [RelayCommand(CanExecute = nameof(CanPlayChart))]
    private void ToggleChartSynth()
    {
        if (CanPlayChart) MidiEnabled = !MidiEnabled;
    }

    private void RaiseChartSynthToggleState()
    {
        OnPropertyChanged(nameof(CanPlayChart));
        OnPropertyChanged(nameof(ChartSynthPlaysStandIn));
        OnPropertyChanged(nameof(ChartSynthToggleTip));
        ToggleChartSynthCommand.NotifyCanExecuteChanged();
        ResetRoutingCommand.NotifyCanExecuteChanged();
    }

    /// <summary>
    ///     Plays the chart's notes through the guitar rig with the built-in voice.
    ///     Note detection and scoring never hear it. Switching it off releases the
    ///     voice's sample pack (the service pushes the change off the UI thread).
    /// </summary>
    public bool ChartSynthEnabled
    {
        get => ChartSynth?.IsChartSynthEnabled ?? false;
        set
        {
            var synth = ChartSynth;
            if (synth == null || synth.IsChartSynthEnabled == value) return;
            synth.SetChartSynthEnabled(value);
            OnPropertyChanged();
        }
    }

    // ---- MIDI Out ---------------------------------------------------------
    //
    // ONE switch plays the chart: MIDI Out (MidiEnabled). A VST instrument plays that
    // plugin; otherwise the built-in guitar / bass voice (never the Windows GS Wavetable).
    // A MIDI device picked in Settings ▸ Audio still receives the notes alongside.

    internal bool HasInstrumentVst => !string.IsNullOrEmpty(SelectedInstrumentVst?.PluginPath);

    internal bool PlaysInstrumentVst => _chartSound.PlaysInstrument(HasInstrumentVst);

    /// <summary>The MIDI preview's note feed goes to a MIDI output device the user
    /// picked in Settings (not the default mapper / GS Wavetable). Read when Out is
    /// switched on and when the instrument changes.</summary>
    public bool PreviewsMidiToExternalDevice { get; private set; }

    /// <summary>Puts the plugin, the built-in synth and the external device in step
    /// with MIDI Out and the instrument choice.</summary>
    internal void ApplyMidiOutRouting()
    {
        var route = _chartSound.Resolve(MidiEnabled, HasInstrumentVst);
        _audioService.IsVstInstrumentEnabled = route.PluginPlays;
        _gainStage.ApplyInstrumentVolume(_gainStage.Resolve(CurrentMix).EffectiveChartSound, HasInstrumentVst);
        ChartSynthEnabled = route.SynthPlays;
        PreviewsMidiToExternalDevice = route.ExternalDevice;
        // A loaded or dropped instrument plugin changes whether the stand-in plays.
        RaiseChartSynthToggleState();
        SoundRouting.Raise();
    }

    /// <summary>The loaded VST instrument can be routed into the rig — false while
    /// plugins run in the out-of-process sandbox.</summary>
    public bool CanRouteInstrumentToRig => ChartSynth?.CanRouteInstrumentToRig ?? false;

    /// <summary>Plays the VST instrument through the guitar rig instead of after the mix.</summary>
    public bool RouteInstrumentToRig
    {
        get => ChartSynth?.RouteInstrumentToRig ?? false;
        set
        {
            var synth = ChartSynth;
            if (synth == null || synth.RouteInstrumentToRig == value) return;
            synth.RouteInstrumentToRig = value;
            SoundRouting.SaveThroughRig(value);
            OnPropertyChanged();
        }
    }

    /// <summary>The synth's tone: the player's own rig instead of the chart's tones.
    /// Saved; <c>ToneRigViewModel</c> hands it to the editor's tone preview.</summary>
    public bool ChartSynthPlaysOwnRig
    {
        get => _chartSound.PlaysOwnRig;
        set
        {
            if (!_chartSound.SetPlaysOwnRig(value)) return;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ChartSynthPlaysSongTones));
            SoundRouting.Raise();
        }
    }

    /// <summary>The other half of the Synth tone switch: the chart's tones (the default).</summary>
    public bool ChartSynthPlaysSongTones
    {
        get => !ChartSynthPlaysOwnRig;
        set
        {
            if (value) ChartSynthPlaysOwnRig = false;
        }
    }

    /// <summary>Re-reads the toggles' availability (the sandbox mode can change under them).</summary>
    public void RefreshChartSynthAvailability()
    {
        OnPropertyChanged(nameof(IsChartSynthAvailable));
        OnPropertyChanged(nameof(CanRouteInstrumentToRig));
        OnPropertyChanged(nameof(RouteInstrumentToRig));
        OnPropertyChanged(nameof(ChartSynthEnabled));
        RaiseChartSynthToggleState();
        SoundRouting.Raise();
        ChartSynthInstrument.Refresh();
    }

    // The pickers refreshed — the model table landed, or the instrument moved:
    // whether the voice packs are installed is known now.
    private void OnChartSynthInstrumentRefreshed()
    {
        OnPropertyChanged(nameof(ChartSynthPlaysStandIn));
        OnPropertyChanged(nameof(ChartSynthToggleTip));
    }

    private string Loc(string key) => _localization[key];

    /// <summary>The MIDI routing card's reset question (design D).</summary>
    public Inspector.InspectorPendingAction ResetRoutingConfirm { get; } = new();

    /// <summary>
    ///     "Reset routing" (design D): asks, then the synth plays the song tones again, the offset goes back to 0 ms and the
    ///     instrument stops going through the rig. The other MIDI cards stay. All three are install settings, not the project's.
    ///     Disabled, like the routing rows, while the chart cannot sound (the card says why).
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanPlayChart))]
    private void ResetRouting() => ResetRoutingConfirm.Ask(_localization.Format("Mixer_Midi_ResetRoutingAsk", 3), () =>
    {
        ChartSynthPlaysSongTones = true;
        MidiOffsetMs = 0;
        RouteInstrumentToRig = false;
    });

    // ==== the Mixer - gain staging with the solo/mute matrix, the six-band EQ, pan, speed and the per-seat drop-tune pedal (the app's one IGuitarMonitorMixer)

    // Mixer surface of the transport: gain staging (master/song/input/MIDI/
    // monitor volumes with the solo/mute matrix), EQ filters and curve, pan,
    // playback speed and pitch shift. Backing fields live at the top of this file;
    // the gain math is TransportGainStage, the per-seat pedal DropTunePedals.
    //
    /// <summary>
    ///     The Mixer tab's six-band parametric EQ (ABI v29).
    ///     <para>
    ///         It REPLACES the three fixed filters this file drives
    ///         (<c>HighPassFreq</c> &amp; co, still below and still on the
    ///         service — the ABI's three fixed sections are unchanged and run
    ///         AHEAD of the six bands, so nothing that used them broke). The
    ///         inspector does not surface them: six typed bands with per-band
    ///         gain, solo, routing and a trim is a strict superset, and showing
    ///         both would give the user two EQs over one signal with no way to
    ///         tell which one they were hearing.
    ///     </para>
    /// </summary>
    public Inspector.EqModuleViewModel Eq { get; private set; } = null!;

    public double Volume
    {
        get => _volume;
        set => SetAndSnap(ref _volume, value, _ => ApplyVolumes());
    }

    public double SongVolume
    {
        get => _songVolume;
        set => SetAndSnap(ref _songVolume, value, _ => ApplyVolumes());
    }

    public double InputVolume
    {
        get => _inputVolume;
        set => SetAndSnap(ref _inputVolume, value, _ => ApplyVolumes());
    }

    public double MidiVolume
    {
        get => _midiVolume;
        set => SetAndSnap(ref _midiVolume, value, _ => ApplyVolumes());
    }

    public double MonitorVolume
    {
        get => _monitorVolume;
        set => SetAndSnap(ref _monitorVolume, value, v => _audioService.MonitorVolume = v);
    }

    /// <summary>The engine's audio-callback load (ABI v46) for the rig footer's CPU
    /// readout; null while no engine runs.</summary>
    public AudioCallbackLoad? ReadCallbackLoad()
        => _audioService.TryGetCallbackLoad(out var load) ? load : null;

    /// <summary>
    /// Digital drop-tune pedal, in semitones (negative = drop, 0 = bypass).
    /// Applied to the live input in front of detection, the FX chain and
    /// monitoring; persisted so the virtual pedalboard survives restarts.
    /// </summary>
    /// <remarks>
    ///     <b>Per SEAT since ABI v31</b> — it reads and writes
    ///     <see cref="DropTunePlayer" />'s pedal, and that seat is the one
    ///     <see cref="DropTuneSeat" /> names. Why, and which seats are saved:
    ///     <see cref="DropTunePedals" />.
    /// </remarks>
    public int InputPitchShiftSemis
    {
        get => _dropTune.Get(DropTunePlayer);
        set
        {
            if (_dropTune.Set(DropTunePlayer, value)) OnPropertyChanged();
        }
    }

    /// <summary>
    ///     Which seat's drop-tune pedal <see cref="InputPitchShiftSemis" />
    ///     addresses. Null / seat 0 for every solo session, where the picker is
    ///     not drawn at all.
    ///     <para>
    ///         Deliberately over the SAME <see cref="VstSeats" /> collection the
    ///         VST rows offer: one roster, one list of seats. Two surfaces
    ///         resolving it separately is how they come to disagree about which
    ///         seats exist.
    ///     </para>
    /// </summary>
    public Tone.UI.ViewModels.PlayMode.RigSeatOption? DropTuneSeat
    {
        get => _dropTuneSeat;
        set
        {
            if (ReferenceEquals(_dropTuneSeat, value)) return;
            _dropTuneSeat = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(DropTunePlayer));
            // The combo shows the NEW seat's pedal, not the one just left.
            OnPropertyChanged(nameof(InputPitchShiftSemis));
        }
    }

    private Tone.UI.ViewModels.PlayMode.RigSeatOption? _dropTuneSeat;

    /// <summary>The seat every drop-tune edit lands on. 0 whenever nothing has
    /// been selected, so no path can silently detune a seat the roster does not
    /// have.</summary>
    public int DropTunePlayer => _dropTune.ResolveSeat(_dropTuneSeat?.Player);

    /// <summary>Whether to offer the drop-tune seat picker at all. One seat is
    /// not a choice, and a dropdown over it is a live-looking control over
    /// nothing.</summary>
    public bool HasMultipleDropTuneSeats => VstSeats.Count > 1;

    /// <summary>
    ///     Playback speed, stored at ONE-PERCENT resolution.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         Deliberately NOT <see cref="SetAndSnap" />, which quantizes the gains to
    ///         a fixed grid. A grid silently ate the fine
    ///         speed keybind: <c>IncreaseSpeed(0.01)</c> from 1.00 produced 1.01,
    ///         rounded back to 1.00, and the setter saw no change — so the step
    ///         could never accumulate either, because the next press read the
    ///         snapped field again. The row did nothing, at any speed, forever.
    ///     </para>
    ///     <para>
    ///         Two decimals is what the readouts print (<c>{0:0.00}x</c>) and what
    ///         the presets are expressed in, and the second branch re-announces so
    ///         a slider that produced an off-grid value is pulled back onto it —
    ///         the same shape <see cref="SetAndSnap" /> uses for that reason.
    ///     </para>
    /// </remarks>
    public double PlaybackSpeed
    {
        get => _playbackSpeed;
        set
        {
            var snap = TransportGainStage.Snap(_playbackSpeed, value, 2, out var snapped);
            if (snap == LevelSnap.Changed)
            {
                _playbackSpeed = snapped;
                _audioService.PlaybackSpeed = snapped;
            }

            if (snap != LevelSnap.Unchanged) OnPropertyChanged();
        }
    }

    private void SetAndSnap(ref double field, double incomingValue, Action<double> updateAction,
        [CallerMemberName] string? propertyName = null)
    {
        var snap = TransportGainStage.Snap(field, incomingValue, 3, out var snapped);
        if (snap == LevelSnap.Changed)
        {
            field = snapped;
            updateAction(snapped);
        }

        if (snap != LevelSnap.Unchanged) OnPropertyChanged(propertyName);
    }

    /// <summary>
    ///     Any channel soloed ⇒ every channel that is NOT soloed is silent,
    ///     whatever its mute flag says (see <see cref="ApplyVolumes" />). One
    ///     definition, because the tone preview asks the same question the mix
    ///     itself answers — a second copy is how the two come apart.
    /// </summary>
    public bool IsAnythingSoloed => CurrentMix.AnySoloed;

    // The levels and the solo/mute matrix as one value; TransportGainStage puts it on the engine.
    private TransportMix CurrentMix => new(_volume, IsMasterMuted, _songVolume, IsSongMuted, IsSongSoloed,
        _inputVolume, IsInputMuted, IsInputSoloed, _midiVolume, IsMidiMuted, IsMidiSoloed);

    private void ApplyVolumes() => _gainStage.Apply(CurrentMix, HasInstrumentVst);

    partial void OnIsSongMutedChanged(bool value) => ApplyVolumes();

    partial void OnIsSongSoloedChanged(bool value) => ApplyVolumes();

    partial void OnIsMasterMutedChanged(bool value) => ApplyVolumes();

    partial void OnIsInputMutedChanged(bool value) => ApplyVolumes();

    partial void OnIsInputSoloedChanged(bool value) => ApplyVolumes();

    partial void OnIsMidiMutedChanged(bool value) => ApplyVolumes();

    partial void OnIsMidiSoloedChanged(bool value) => ApplyVolumes();

    public void IncreaseSpeed(double step) => PlaybackSpeed = Math.Min(ChartEditorConstants.PlaybackSpeedMax, PlaybackSpeed + step);

    public void DecreaseSpeed(double step) => PlaybackSpeed = Math.Max(ChartEditorConstants.PlaybackSpeedMin, PlaybackSpeed - step);

    partial void OnPanChanged(double value)
    {
        _audioService.Pan = value;
    }

    partial void OnPitchShiftChanged(double value)
    {
        _audioService.PitchShift = value;
    }

    partial void OnHighPassQChanged(double value)
    {
        _audioService.HighPassQ = value;
    }

    partial void OnLowPassQChanged(double value)
    {
        _audioService.LowPassQ = value;
    }

    partial void OnBandPassQChanged(double value)
    {
        _audioService.BandPassQ = value;
    }

    partial void OnHighPassFreqChanged(double value)
    {
        _audioService.HighPassFreq = value;
    }

    partial void OnLowPassFreqChanged(double value)
    {
        _audioService.LowPassFreq = value;
    }

    partial void OnBandPassFreqChanged(double value)
    {
        _audioService.BandPassFreq = value;
    }

    /// <summary>
    /// Resets one mixer/DSP parameter to its default value. Keys are the names the
    /// Mix / Tempo popovers and the EQ module pass as their reset parameter; the defaults live here so views
    /// never carry domain constants (butterworth Q, filter band edges, ...).
    /// </summary>
    [RelayCommand]
    private void ResetMixerParameter(string? key)
    {
        switch (key)
        {
            case "MasterSlider": Volume = 1.0; break;
            case "SongGainSlider": SongVolume = 1.0; break;
            case "InputGainSlider": InputVolume = 1.0; break;
            case "MidiInstSlider": MidiVolume = 1.0; break;
            case "TrackPanSlider": Pan = 0.0; break;
            case "SpeedSlider": PlaybackSpeed = 1.0; break;
            case "PitchShiftSlider": PitchShift = 0; break;
            case "MetronomeVolumeSlider": ClickVolumes.MetronomeVolume = 100; break;
            case "ClapVolumeSlider": ClickVolumes.ClapVolume = 100; break;
            case "HighPassSlider": HighPassFreq = 20; break;
            case "HighPassQSlider": HighPassQ = 0.707; break;
            case "LowPassSlider": LowPassFreq = 20000; break;
            case "LowPassQSlider": LowPassQ = 0.707; break;
            case "BandPassSlider": BandPassFreq = 20; break;
            case "BandPassQSlider": BandPassQ = 0.707; break;
        }
    }

    /// <summary>
    ///     The Mix popover's footer: every level back to unity at once — master
    ///     included, so a bus left at 0.2 comes back with the rest.
    /// </summary>
    [RelayCommand]
    private void ResetMixLevels()
    {
        Volume = 1.0;
        SongVolume = 1.0;
        InputVolume = 1.0;
        MidiVolume = 1.0;
    }

    /// <summary>
    ///     The Tempo popover's SPEED PRESETS. String parameter for the reason
    ///     above, and parsed invariantly so a German locale does not read "0.65"
    ///     as 65.
    /// </summary>
    [RelayCommand]
    private void SetSpeedPreset(string? percent)
    {
        if (double.TryParse(percent, NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
            PlaybackSpeed = value;
    }

    /// <summary>The Tempo popover's footer: back to 1.00x / 0 st.</summary>
    [RelayCommand]
    private void ResetTempo()
    {
        PlaybackSpeed = 1.0;
        PitchShift = 0;
    }

    // ==== what the Mix / Tempo / Tools popovers add - the pitch note, the plugin rescan and drag-to-reorder

    /// <summary>
    ///     What the transport bar's Mix / Tempo / Tools popovers show that nothing
    ///     else on this view model already carried: the INPUT LEVEL meter, the click
    ///     levels, the PITCH note, and the Tools panel's plugin rescan and
    ///     drag-to-reorder. Every member reads real engine state or runs a real verb;
    ///     a drawn control that does nothing does not belong here.
    /// </summary>
    /// <summary>The Mix popover's INPUT LEVEL meter (peak, readout, clip flag); the view's clock drives <c>Poll</c>.</summary>
    public TransportInputMeter InputMeter { get; }

    /// <summary>The metronome and clap levels, in the Mix popover and the in-game audio settings.</summary>
    public ClickVolumesViewModel ClickVolumes { get; }

    /// <summary>The toolbar's Rocksmith mix switch.</summary>
    public Presentation.Screens.Editor.RocksmithMixViewModel RocksmithMix { get; }

    RocksmithMixState IGuitarMonitorMixer.RocksmithMix => RocksmithMix.State;

    /// <summary>
    ///     Tools → "Rescan plugin folders". Re-runs the same scan the constructor
    ///     fires once, so a plugin installed after launch appears without a
    ///     restart.
    /// </summary>
    /// <remarks>
    ///     It deliberately does NOT re-run <c>RestoreLastVstSelections</c>: that
    ///     re-adds the persisted chain, so a rescan would duplicate every slot
    ///     the user already has. The lists are rebuilt around the "None" sentinel
    ///     and the current selections are re-pointed at the refreshed instances
    ///     by PATH, because <c>VstPluginInfo</c> is compared by reference in the
    ///     ComboBox and a fresh scan mints new ones.
    /// </remarks>
    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task RescanVstPluginsAsync()
    {
        IsRescanningVstPlugins = true;
        try
        {
            var plugins = await Task.Run(() =>
            {
                try
                {
                    return _audioService.ScanVstPlugins();
                }
                catch (Exception ex)
                {
                    _logger?.Warning(AppLogCategory.Audio,
                        "Rescanning the VST3 folders failed; the plugin list is unchanged.", ex);
                    return null;
                }
            }).ConfigureAwait(true);

            if (plugins == null) return;

            var selectedInstrumentPath = SelectedInstrumentVst?.PluginPath;

            AvailableVstPlugins.Clear();
            InstrumentVstPlugins.Clear();
            var none = new VstPluginInfo { Name = _localization["Inspector_None"], PluginPath = "" };
            AvailableVstPlugins.Add(none);
            InstrumentVstPlugins.Add(none);

            foreach (var p in VstSelectionStore.Vst3Only(plugins))
            {
                AvailableVstPlugins.Add(p);
                InstrumentVstPlugins.Add(p);
            }

            SelectedInstrumentVst =
                InstrumentVstPlugins.FirstOrDefault(p =>
                    string.Equals(p.PluginPath, selectedInstrumentPath, StringComparison.OrdinalIgnoreCase))
                ?? InstrumentVstPlugins[0];

            VstPluginScans++;
        }
        finally
        {
            IsRescanningVstPlugins = false;
        }
    }

    /// <summary>True while <see cref="RescanVstPluginsCommand" /> is walking the
    /// VST3 folders — the footer action disables itself rather than queueing a
    /// second walk of the same directories.</summary>
    [ObservableProperty] private bool _isRescanningVstPlugins;

    /// <summary>How many times the plugin folders have been scanned this
    /// session, the constructor's one included. Test seam: it is the only
    /// observable proof that "Rescan plugin folders" did something.</summary>
    internal int VstPluginScans { get; private set; } = 1;

    /// <summary>
    ///     Move one VST3 slot to an arbitrary position — what a DRAG produces. False, and
    ///     nothing written or pushed, for an out-of-range or no-op move
    ///     (<see cref="GuitarVstChainController.Move" />).
    /// </summary>
    public bool MoveGuitarSlot(int fromIndex, int toIndex) => _vstChain.Move(fromIndex, toIndex);

    // ==== the VST surface - the guitar FX chain's slots, the instrument VST and the engine events that mirror plugin state back

    // VST surface of the transport: guitar FX chain (slot wiring, reorder,
    // persist, engine sync), instrument VST selection/editor lifecycle, and the
    // audio-service event handlers that mirror native plugin state back into the
    // UI. Backing fields live at the top of this file; the chain itself is
    // GuitarVstChainController and the saved selections VstSelectionStore.
    public ObservableCollection<VstChainSlotViewModel> GuitarVstChain => _vstChain.Slots;

    /// <summary>
    ///     This chain behind <see cref="IVstRack" /> — what the SHARED plugin rack
    ///     (<c>Views/PlayMode/VstRackView</c>, the same view RigLab's Plugins tab
    ///     draws) binds in the Tools popover and the Amp/FX panel. Created on
    ///     first use and kept, so both surfaces bind ONE adapter.
    /// </summary>
    public IVstRack VstRack => _vstRack ??= new TransportVstRack(this);

    private TransportVstRack? _vstRack;

    /// <summary>The seats every VST slot's picker offers — ONE collection shared by every row
    /// (<see cref="GuitarVstChainController.Seats" />).</summary>
    public ObservableCollection<RigSeatOption> VstSeats => _vstChain.Seats;

    /// <summary>
    ///     Replace the seats the VST rows offer, or collapse
    ///     back to single player with a null/one-entry list.
    ///     <para>
    ///         Meant to be pushed by the SAME call that points the Amp &amp; FX
    ///         rig at a seat, so the two surfaces cannot offer different seats.
    ///         No product code raises more than one seat (there is no couch co-op),
    ///         so the list stays single-seat. The transport is
    ///         a DI singleton with no session dependency, which is why this is a
    ///         push and not a pull.
    ///     </para>
    ///     <para>
    ///         The list is mutated in place rather than replaced: every slot holds
    ///         a reference to it, and swapping the instance would leave existing
    ///         rows bound to a dead collection.
    ///     </para>
    /// </summary>
    public void SetVstSeats(IReadOnlyList<RigSeatOption>? seats)
    {
        var keep = DropTunePlayer;

        _vstChain.SetSeats(seats);

        // The DROP TUNE picker rides the same list (ABI v31). Keep the seat
        // being edited selected across a roster edit when it survives — a
        // rename must not move somebody's pedal — and collapse to seat 0 when
        // the run that owned the extra seats is over.
        DropTuneSeat = VstSeats.FirstOrDefault(s => s.Player == keep) ?? VstSeats[0];
        OnPropertyChanged(nameof(HasMultipleDropTuneSeats));
    }

    private void OnAudioInstrumentVstLoadChanged(object? sender, bool loaded)
    {
        _ui.PostNormal(() =>
        {
            IsInstrumentVstReady = loaded;
            IsInstrumentVstLoading = _audioService.IsInstrumentVstLoading;
            // A load lands in-process or in the sandbox; the route toggle's
            // availability follows that mode.
            RefreshChartSynthAvailability();
        });
    }

    private void OnAudioGuitarVstSlotLoadChanged(object? sender, (Guid SlotId, bool Loaded) e)
    {
        _ui.PostNormal(() =>
        {
            _vstChain.OnSlotLoadChanged(e.SlotId, e.Loaded);
        });
    }

    private void OnAudioGuitarVstSlotEditorClosed(object? sender, Guid slotId)
    {
        _ui.PostNormal(() =>
        {
            _vstChain.OnSlotEditorClosed(slotId);
        });
    }

    private void OnAudioInstrumentVstEditorClosed(object? sender, EventArgs e)
    {
        _ui.PostNormal(() =>
        {
            // The window is already gone; just sync the toggle without
            // echoing a redundant hide back to the engine.
            _suppressInstrumentEditorToggle = true;
            try { InstrumentVstGuiOpen = false; }
            finally { _suppressInstrumentEditorToggle = false; }
        });
    }

    /// <summary>
    /// Mirrors the already-pushed VST selections into the UI-bound
    /// collections (the chain through <see cref="GuitarVstChainController.Restore" />).
    /// </summary>
    private void RestoreLastVstSelections(
        List<VstChainEntry> chain, List<VstChainEntry> loadable, string? instrumentPath)
    {
        _vstChain.Restore(chain, loadable,
            _localization["Toolbar_FxChain_NotLoaded"], _localization["Toolbar_FxChain_NotLoadedTip"]);

        if (instrumentPath != null)
        {
            var match = InstrumentVstPlugins.FirstOrDefault(p =>
                string.Equals(p.PluginPath, instrumentPath, StringComparison.OrdinalIgnoreCase));
            if (match != null) SelectedInstrumentVst = match;
        }
    }

    private string PluginDisplayName(string path)
    {
        var match = AvailableVstPlugins.FirstOrDefault(p =>
            string.Equals(p.PluginPath, path, StringComparison.OrdinalIgnoreCase));
        return match?.Name ?? Path.GetFileNameWithoutExtension(path);
    }

    /// <summary>
    ///     Appends the plugin the picker just selected. Reached ONLY through
    ///     <c>OnAddGuitarVstSelectionChanged</c> — the shared rack
    ///     (<c>VstRackView</c>, in the Tools popover and the Amp/FX panel) binds
    ///     <c>SelectedItem</c> through <see cref="VstRack" />, never a command,
    ///     so picking IS the gesture and
    ///     there is no button to press. It carried a <c>[RelayCommand]</c> until
    ///     0.58 and the generated property was bound by nothing.
    /// </summary>
    private void AddGuitarVstFromSelection()
    {
        var selection = AddGuitarVstSelection;
        if (selection == null || string.IsNullOrEmpty(selection.PluginPath)) return;
        _vstChain.Add(
            // Player 0 explicitly: a slot added from the picker is the
            // single-player chain, and there is no seat picker to say otherwise.
            new VstChainEntry
            { Id = Guid.NewGuid(), PluginPath = selection.PluginPath, Bypass = false, Player = 0 },
            persistChain: true, pushToEngine: true);
        AddGuitarVstSelection = null;
    }

    partial void OnAddGuitarVstSelectionChanged(VstPluginInfo? value)
    {
        if (value != null && !string.IsNullOrEmpty(value.PluginPath))
            AddGuitarVstFromSelection();
    }

    partial void OnVstEnabledChanged(bool value)
    {
        _audioService.IsVstEffectEnabled = value;
    }

    partial void OnSelectedInstrumentVstChanged(VstPluginInfo? value)
    {
        if (value != null && !string.IsNullOrEmpty(value.PluginPath))
        {
            var firstSelection = !_hasEverLoadedInstrumentVst;
            _hasEverLoadedInstrumentVst = true;

            if (firstSelection)
            {
                MidiEnabled = true;
                if (_vstStore.RestoreComplete) InstrumentVstGuiOpen = true;
            }

            // Optimistically reflect "loading" while the native side scans
            // sample libraries; the audio service will fire
            // InstrumentVstLoadChanged once attach completes (or fails).
            IsInstrumentVstReady = false;
            IsInstrumentVstLoading = true;

            var wantEditor = _vstStore.RestoreComplete && InstrumentVstGuiOpen;
            _audioService.LoadInstrumentVst(value.PluginPath, openEditorAfterLoad: wantEditor);
        }
        else
        {
            // MIDI Out stays as the user left it: without a plugin it plays the
            // built-in synth.
            _audioService.LoadInstrumentVst("");
            InstrumentVstGuiOpen = false;
            _hasEverLoadedInstrumentVst = false;
            IsInstrumentVstReady = false;
            IsInstrumentVstLoading = false;
        }

        ApplyMidiOutRouting();
        _vstStore.SaveLastPath(false, value?.PluginPath ?? string.Empty);
    }

    partial void OnInstrumentVstGuiOpenChanged(bool value)
    {
        if (_suppressInstrumentEditorToggle) return;
        _audioService.ToggleInstrumentVstEditor(value);
    }

    partial void OnMidiEnabledChanged(bool value) => ApplyMidiOutRouting();
}
