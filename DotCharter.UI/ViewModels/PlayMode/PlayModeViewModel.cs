// PlayModeViewModel: the Play Mode shell surface's child view models, the events the shell listens to, and the wiring between them.

using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DotCharter.Core.Graphics;
using DotCharter.Services.Audio.LivePlay;
using DotCharter.Services.Gameplay.Leaderboards;
using DotCharter.Services.Gameplay.Profiles;
using DotCharter.Services.Gameplay.Stats;
using DotCharter.Services.Library;
using DotCharter.Services.Parsing.Rscp;
using DotCharter.UI.ViewModels.Editor;
using DotCharter.UI.ViewModels.Panels;
using DotCharter.Services.Audio.Coordination;
using DotCharter.Services.Session;
using DotCharter.Rendering.Data;
using DotCharter.UI.Controls;

namespace DotCharter.UI.ViewModels.PlayMode;

/// <summary>
///     The Play Mode shell surface: Start → Song select → Get Ready → Countdown →
///     Gameplay (in the editor surface, driven by Live Play) → Results → Retry /
///     Song select / editor bridge. The editor remains untouched; gameplay reuses
///     its transport, Live Play session and 3D highway.
///     <para>
///         Every job is a collaborator with its own view model, and this class
///         only builds and wires them: <see cref="Navigator" /> (which screen is up),
///         <see cref="LaunchScreen" /> (the front door), <see cref="GetReady" />
///         (the run's setup), <see cref="Starter" /> (countdown, start, count-in,
///         end watch), <see cref="Run" /> (pause, exits, results, Esc),
///         <see cref="RunResults" /> and <see cref="ListenBack" /> (the results
///         screen), <see cref="ToneRig" />, <see cref="Settings" />,
///         <see cref="AmpFx" /> and <see cref="Setlists" />. Views bind through
///         those names. A new job is a new collaborator, never a partial file.
///     </para>
/// </summary>
public sealed partial class PlayModeViewModel : ObservableObject, IPlayModeSettingsHost, IPlaySetlistHost, IRunShell
{
    private readonly IPlayerProfileService _profiles;
    private readonly IConfigurationService _configService;
    private readonly LivePlayViewModel? _livePlay;
    private readonly RsTonePlaybackCoordinator? _rsToneCoordinator;

    /// <summary>Dynamic backing mix (0.21): ducks the player's stem on a miss and
    /// swells it back on a streak. Run-scoped engine gain only — started on entering
    /// the Playing screen, restored on every way off it (never persists).</summary>
    private readonly RunBackingMix _backingMix;

    /// <summary>Get Ready's input-signal probe: the polled input level and the
    /// dead-input flag, running only while that screen is up.</summary>
    public InputSignalProbe SignalProbe { get; }

    /// <summary>Pre-play guided tuning check (0.21), shown on the Tuning-check
    /// screen and driven off the input tap while that screen is up.</summary>
    public GuidedTuningCheckViewModel GuidedTuning { get; }

    /// <summary>Get Ready's "Play in my tuning" row: the player's own tuning, the
    /// per-profile opt-in, and the semitones a run shifts the song by.</summary>
    public TuningMatchViewModel TuningMatch { get; }

    /// <summary>Get Ready's per-song drop tuner: the guitar stays in standard and the
    /// run shifts the input down to the song. Wins over <see cref="TuningMatch" />.</summary>
    public DropTunerViewModel DropTuner { get; }

    /// <summary>Editing one of the song's tones on the rig and saving it into the
    /// package. Null without a tone coordinator (headless hosts).</summary>
    public SongToneEditViewModel? SongToneEdit { get; }

    /// <summary>The Amp &amp; FX rig overlay: its open flag, the shared chain, the
    /// gated rig screen and the AI tone panel's host half. Injected (one per
    /// process, like this view model); built without DI as a rig whose factories
    /// yield nothing.</summary>
    public PlayModeToneRigViewModel ToneRig { get; }

    /// <summary>The settings modal (§6.5): its open flag, the AppConfig-backed
    /// values, the search, the meters and the per-section reset. Injected (one per
    /// process, like this view model); built without DI over the collaborators
    /// this view model was given. Reads the run's state back through
    /// <see cref="IPlayModeSettingsHost" />.</summary>
    public PlayModeSettingsViewModel Settings { get; }

    /// <summary>Setlists: Song Select's picker, Results' Next, Pause's Skip/End.</summary>
    public PlaySetlistViewModel Setlists { get; }

    /// <summary>Song Select's list: the library scan, facets, filters, search,
    /// sort and chips. Its view binds <c>SongSelect.…</c>; the chosen song is
    /// <see cref="LaunchScreenViewModel.SelectedSong" />.</summary>
    public SongSelectViewModel SongSelect { get; }

    /// <summary>The Results screen's board for the run just finished: score,
    /// bests, sections, timing and leaderboard. Its view binds <c>RunResults.…</c>.</summary>
    public RunResultsViewModel RunResults { get; }

    /// <summary>The Results screen's listen-back to the run just played. Its view
    /// binds <c>ListenBack.…</c>.</summary>
    public RunListenBackViewModel ListenBack { get; }

    /// <summary>The Get Ready tones card: the song's in-game tone conversion, its
    /// per-song tone preference and the chips that open a tone for editing. Its
    /// view binds <c>Tones.…</c>.</summary>
    public PlaySongTonesViewModel Tones { get; }

    /// <summary>The launch screen, Song Select's detail rail and the song opening:
    /// its views bind <c>LaunchScreen.…</c>. A loaded song comes back as a
    /// <see cref="RunRequest" /> to <c>PrepareRun</c>.</summary>
    public LaunchScreenViewModel LaunchScreen { get; }

    /// <summary>The run's setup and the Get Ready screen that shows it: its views
    /// bind <c>GetReady.…</c>, and the run start reads the player's picks from it.</summary>
    public GetReadyViewModel GetReady { get; }

    /// <summary>The countdown, the run start, the count-in and the end-of-song
    /// watch. The Countdown screen binds <c>Starter.…</c>.</summary>
    public RunStarter Starter { get; }

    /// <summary>The run once started: pause, resume, restart, abort, fail-out,
    /// results, the exits and Esc. The Pause, Failed and Results screens bind
    /// <c>Run.…</c>.</summary>
    public RunController Run { get; }

    /// <summary>Play Mode's own centered, scrimmed Amp/FX overlay
    /// (Views/PlayMode/AmpFxOverlayView around Views/Shell/AmpFxPanel).</summary>
    public AmpFxOverlay AmpFx { get; } = new();

    // Shell collaborators (browser, live play, transport, sessions) are
    // optional so navigation/flow logic stays unit-testable without
    // standing up the whole editor; DI supplies all of them in the app.
    public PlayModeViewModel(
        IPlayerProfileService profiles,
        IGameplayStatsService stats,
        ILeaderboardService leaderboards,
        ProjectState projectState,
        ILocalizationService localization,
        IConfigurationService configService,
        IProjectSessionService projectSession,
        ILibraryService library,
        IAppLogger logger,
        DotCharter.Tone.Audio.Dsp.Presets.IDspTonePresetService tonePresets,
        IAudioPlaybackService audio,
        DotCharter.Services.Audio.LivePlay.Takes.ILiveTakeStore takeStore,
        IChartGenreIndex chartGenres,
        IExportTargetWriter files,
        SongBrowserViewModel? songBrowser = null,
        LivePlayViewModel? livePlay = null,
        TransportViewModel? transport = null,
        StemMixerViewModel? stemMixer = null,
        RsTonePlaybackCoordinator? rsToneCoordinator = null,
        PlayModeToneRigViewModel? toneRig = null,
        PlayModeSettingsViewModel? settings = null,
        PlaySetlistViewModel? setlists = null,
        Func<ILatencyCalibrationPrompt?>? latencyPrompt = null)
    {
        _profiles = profiles;
        _configService = configService;
        _livePlay = livePlay;
        _rsToneCoordinator = rsToneCoordinator;
        Navigator = new PlayModeNavigator(localization, () => GetReady?.FlowSongTitle ?? "");
        Navigator.ScreenChanged += OnScreenChanged;
        Navigator.PropertyChanged += OnNavigatorPropertyChanged;
        GuidedTuning = new GuidedTuningCheckViewModel(audio, localization);
        TuningMatch = new TuningMatchViewModel(profiles, localization);
        DropTuner = new DropTunerViewModel(configService, localization);
        RunResults = new RunResultsViewModel(localization, leaderboards);
        SongSelect = new SongSelectViewModel(localization, library, stats, configService, files, chartGenres, songBrowser);
        LaunchScreen = new LaunchScreenViewModel(
            new LaunchServices(localization, stats, configService, profiles, audio, files, projectSession, projectState, logger),
            SongSelect, Navigator, new RunEntry(() => Starter?.EndRun(), request => GetReady?.PrepareRun(request), error => GetReady?.FlowError = error),
            work => Dispatcher.UIThread.Post(work, DispatcherPriority.Background), songBrowser, latencyPrompt);
        LaunchScreen.PropertyChanged += OnLaunchScreenPropertyChanged;
        var schedulePeriodic = new DotCharter.Tone.UI.Platform.AvaloniaUiDispatcher().SchedulePeriodic;
        SignalProbe = new InputSignalProbe(() => livePlay?.ReadInputPeak() ?? 0f, schedulePeriodic);
        _backingMix = new RunBackingMix(stemMixer?.Tracks, new StemDuckFollower(audio), logger);
        var sideEffects = new RunSideEffects(transport, livePlay, _backingMix, projectState, () => rsToneCoordinator?.EndRun());
        ListenBack = new RunListenBackViewModel(audio, takeStore, files, stemMixer, localization, logger);
        ToneRig = toneRig ?? PlayModeToneRigViewModel.Detached(projectState, transport, livePlay, audio);
        Tones = new PlaySongTonesViewModel(configService, tonePresets, localization, logger, rsToneCoordinator,
            () => new PlaySongToneContext(GetReady?.FlowSong?.Inner?.Song.PackagePath, GetReady?.FlowSong?.SongIdentity,
                projectState.ActiveArrangement, (projectState.ActiveProject?.ToneDefinitions.Count ?? 0) > 0),
            rsToneCoordinator is null ? null : new Func<SongToneChip, bool>(EditSongTone));
        ToneRig.ToneSetApplied += Tones.Refresh;
        GetReady = new GetReadyViewModel(new GetReadyServices(localization, configService, projectState, stats, audio),
            new GetReadyParts(Tones, DropTuner, TuningMatch, GuidedTuning, _backingMix), Navigator, stemMixer,
            new GetReadyHooks(livePlay == null ? null : () => livePlay.Scoreboard.Streak, () => Settings?.SampleInputLevel(),
                () => Starter?.BeginCountdown(), () => Run?.NoOverlayOpen() != false, () => LaunchScreen.SelectedArrangement?.Label));
        ToneRig.SongContextSource = () => (GetReady.FlowSongTitle, GetReady.FlowSongArtist);
        ToneRig.OpenSettingsRequested += () => OpenSettingsRequested?.Invoke();
        ToneRig.Closed += () => SongToneEdit?.End();
        Settings = settings ?? new PlayModeSettingsViewModel(projectState, localization,
            new Presentation.Screens.Settings.CuratedSettingsViewModel([], [], localization, new Presentation.Dialogs.DialogsSlot(), null),
            configService, transport, audio);
        Settings.AttachHost(this);
        Setlists = setlists ?? new PlaySetlistViewModel(localization);
        Setlists.AttachHost(this);

        var runServices = new RunServices(projectState, configService, localization, logger, audio, rsToneCoordinator, schedulePeriodic);
        var seams = new RunSeams(this, transport, livePlay, livePlay?.Meters);
        Starter = new RunStarter(runServices, seams, Navigator, sideEffects, new RunStartHooks(
            ReadRunAudioSettings, ListenBack.Reset, hint => GetReady.FlowError = hint, Tones.MarkLoadingIfPrepareInFlight,
            () => $"Song='{GetReady.FlowSongTitle}', arrangement='{GetReady.FlowArrangement}'",
            () => $"UseInGameTones={UseInGameTones}, HasInGameTones={Tones.HasInGameTones}, songPref={Tones.SongTonePreferenceIndex}"));
        // Esc closes the topmost first: the launch panels, the settings modal, the rig's layers, Amp/FX.
        Run = new RunController(runServices, seams, Starter, Navigator, [LaunchScreen, Settings, ToneRig, AmpFx],
            new RunControlHooks(() => GetReady.FlowSong != null, () => LaunchScreen.SelectedSong != null,
                SongSelect.RefreshSongStats, ShowResults, ListenBack.StopAsync));

        _profiles.ActiveProfileChanged += _ =>
        {
            ListenBack.Reset();
            OnPropertyChanged(nameof(ActiveProfileName));
            TuningMatch.ReloadProfile();
            SongSelect.RefreshSongStats();
        };
        // Take finalization (WAV close + Opus encode) runs off-thread and lands a
        // second or two AFTER the results screen appears — that is when
        // listen-back becomes offerable, not before.
        _livePlay?.RunArchive.TakeSaved += takeFile => ListenBack.OnTakeSaved(takeFile, CurrentScreen == PlayModeScreen.Results);

        if (_rsToneCoordinator is { } toneCoordinator)
        {
            SongToneEdit = new SongToneEditViewModel(
                toneCoordinator,
                () => ToneRig.Pedalboard?.BuildCurrentRig(),
                // Library songs only: an own chart edits its tones in the Tone Designer.
                () => string.IsNullOrWhiteSpace(GetReady.FlowSong?.Inner?.Song.PackagePath) ? null : GetReady.FlowSong?.SongIdentity,
                Tones.RefreshAsync,
                () => ToneRig.IsPedalboardOpen = false,
                localization);
        }

        // Field writes, not properties: loading config must not save it back.
        var appConfig = _configService.LoadAppConfig();
        _useInGameTones = appConfig.UseInGameTones;
        _showGameplayToneHud = appConfig.ShowGameplayToneHud;

        // The best for the song the run just finished, on its Song Select row.
        void ShowResults(LivePlaySessionReport report)
        {
            RunResults.Show(report);
            GetReady.FlowSong?.ApplyStats(stats.GetBestForSong(report.SongKey));
        }
    }

    // What a run changes outside itself, read from Get Ready's picks once per start.
    private RunAudioSettings ReadRunAudioSettings()
    {
        var config = _configService.LoadAppConfig();
        return new RunAudioSettings(
            // Down only: DropTunerViewModel only answers a step for a path it can honour. Tuning-match
            // transpose brings the SONG to the player's tuning on the engine's Rubber Band stretcher;
            // the drop tuner answers the same question, so the two never stack.
            new RunPitch(DropTuner.EffectiveSemitones, DropTuner.IsOn ? 0 : TuningMatch.EffectiveSemitones),
            // Practice speed: the player's pick.
            Math.Clamp(GetReady.PracticeSpeedPercent, 25, 100) / 100.0,
            // Highway scroll speed for THIS run. GetReady.RunScrollSpeed was seeded from the
            // resolver on the pre-song card and may have been typed over, so it is the
            // per-run value and wins outright; AppConfig is never written.
            HighwaySpeedPolicy.ClampScrollSpeed((float)GetReady.RunScrollSpeed),
            // The gameplay metronome for the whole run (persisted setting);
            // AudioPlaybackCoordinator ORs this with the editor toggle.
            config.GameplayMetronomeEnabled,
            // A click on every charted note, scheduled sample-accurately on the RAW
            // transport axis so a clap lands ON its note — a reference for judging your own timing.
            config.GameplayClapsEnabled,
            GetReady.MuteMyInstrument,
            GetReady.SelectedFlowArrangement?.Arrangement);
    }

    /// <summary>App-wide persisted toggle: rebuild the loaded song's Rocksmith
    /// tones on the in-house rig and switch them live during the run, instead of
    /// the manual pedalboard. Off by default; no effect on songs without tones or
    /// builds without the native DSP.</summary>
    [ObservableProperty] private bool _useInGameTones;

    partial void OnUseInGameTonesChanged(bool value)
    {
        var config = _configService.LoadAppConfig();
        config.UseInGameTones = value;
        _configService.SaveAppConfig(config);

        // The toggle is LIVE mid-run: ON takes over the rig at the current
        // playhead, OFF restores the player's manual chain. Order matters twice:
        // the config save above comes first (BeginRun re-reads it), and BeginRun
        // runs BEFORE the refresh below, because BeginRun skips while a prepare
        // is in flight.
        if (CurrentScreen is PlayModeScreen.Playing or PlayModeScreen.Paused)
        {
            if (value && Tones.HasInGameTones) _rsToneCoordinator?.BeginRun();
            else if (!value) _rsToneCoordinator?.EndRun();
        }

        Tones.Refresh(); // re-evaluate the badge for the loaded song
    }

    /// <summary>Show the active tone name in the gameplay HUD and flash it on a
    /// switch. On by default; independent of <see cref="UseInGameTones" />.
    /// Persisted at once and mirrored to the render channel so a flip applies live.</summary>
    [ObservableProperty] private bool _showGameplayToneHud = true;

    partial void OnShowGameplayToneHudChanged(bool value)
    {
        GameplayToneHud.Enabled = value;
        var config = _configService.LoadAppConfig();
        config.ShowGameplayToneHud = value;
        _configService.SaveAppConfig(config);
    }

    // A chip was clicked: put that tone on the rig and open it, with the edit bar over it.
    private bool EditSongTone(SongToneChip chip)
    {
        if (SongToneEdit is not { } edit || ToneRig.Pedalboard is null) return false;
        if (!edit.Begin(chip.Name, chip.IsEdited)) return false;
        ToneRig.OpenPedalboard();
        return true;
    }

    public string ActiveProfileName => _profiles.ActiveProfile.DisplayName;

    /// <summary>Editor bridge from the results' section breakdown: open at a section
    /// (the run is unwound first, as on every editor bridge).</summary>
    [RelayCommand]
    private Task OpenSectionInEditor(SectionRow? row) => row == null ? Task.CompletedTask : Run.OpenInEditorAtAsync(row.StartMs);

    // ---- Shell events and the run's requests --------------------------------------

    /// <summary>Raised when the user leaves Play Mode for the editor.</summary>
    public event Action? ExitToEditorRequested;

    /// <summary>Raised when Play Mode hands the player to the shell's Home: Start's
    ///     button, Esc on Song Select, and the pause menu's Home.</summary>
    public event Action? HomeRequested;

    /// <summary>Raised by the menu's Settings entry; the shell owns the tab.</summary>
    public event Action? OpenSettingsRequested;

    /// <summary>Shell should show the editor surface (gameplay runs there).</summary>
    public event Action? ShowEditorSurfaceRequested;

    /// <summary>Shell should show the Play Mode surface again (results).</summary>
    public event Action? ShowPlayModeSurfaceRequested;

    /// <summary>Raised by Riff Repeater: the shell shows the practice/loop
    /// strip on the gameplay HUD for the rest of this run.</summary>
    public event Action? RiffRepeaterRequested;

    /// <summary>Pause variant of ShowPlayModeSurfaceRequested: the shell
    /// switches surfaces but KEEPS the gameplay chrome hidden, so the pause
    /// menu floats over the frozen-highway backdrop uninterrupted.</summary>
    public event Action? ShowPauseSurfaceRequested;

    /// <summary>Set by the window: captures the CURRENT window contents
    /// (including the native highway) right before pausing. Airspace makes a
    /// live overlay impossible; a still frame of a paused game is identical.</summary>
    public Func<Avalonia.Media.Imaging.Bitmap?>? PauseBackdropProvider { get; set; }

    [ObservableProperty] private Avalonia.Media.Imaging.Bitmap? _pauseBackdrop;

    void IRunShell.ShowEditorSurface() => ShowEditorSurfaceRequested?.Invoke();

    void IRunShell.ShowPlayModeSurface() => ShowPlayModeSurfaceRequested?.Invoke();

    void IRunShell.ShowPauseSurface() => ShowPauseSurfaceRequested?.Invoke();

    void IRunShell.GoHome() => HomeRequested?.Invoke();

    void IRunShell.ExitToEditor() => ExitToEditorRequested?.Invoke();

    void IRunShell.OpenRiffRepeater() => RiffRepeaterRequested?.Invoke();

    void IRunShell.FreezeBackdrop() => PauseBackdrop = PauseBackdropProvider?.Invoke();

    void IRunShell.ClearBackdrop()
    {
        var old = PauseBackdrop;
        PauseBackdrop = null;
        old?.Dispose();
    }

    // ---- Hosts: what the settings modal and the setlists read back ---------------

    /// <summary>The settings modal's one read of the run chain's flag.</summary>
    bool IPlayModeSettingsHost.RunSideEffectsApplied => Starter.IsRunApplied;

    int IPlayModeSettingsHost.PracticeSpeedPercent => GetReady.PracticeSpeedPercent;

    void IPlayModeSettingsHost.OpenFullSettings() => OpenSettingsRequested?.Invoke();

    PlaySongItem? IPlaySetlistHost.SelectedSong => LaunchScreen.SelectedSong;

    int IPlaySetlistHost.PracticeSpeedPercent
    {
        get => GetReady.PracticeSpeedPercent;
        set => GetReady.PracticeSpeedPercent = value;
    }

    SongArrangementFact? IPlaySetlistHost.SelectedArrangement => LaunchScreen.SelectedArrangement;

    Task<bool> IPlaySetlistHost.OpenSongAsync(string songKey, string arrangementName) =>
        LaunchScreen.OpenSongAsync(songKey, arrangementName);

    IRelayCommand IPlaySetlistHost.BackToSongSelectCommand => Run.BackToSongSelectCommand;

    IRelayCommand IPlaySetlistHost.AbortToSongSelectCommand => Run.AbortToSongSelectCommand;

    // The setlist picker listens for a new pick on the host.
    private void OnLaunchScreenPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(LaunchScreenViewModel.SelectedSong)) OnPropertyChanged(e);
    }

    // ---- Navigation ----------------------------------------------------------

    /// <summary>Which screen is up, its <c>Is*Screen</c> gates and the
    /// screen-reader announcement. The root forwards the bound names.</summary>
    public PlayModeNavigator Navigator { get; }

    public PlayModeScreen CurrentScreen
    {
        get => Navigator.CurrentScreen;
        set => Navigator.CurrentScreen = value;
    }

    /// <summary>What a screen reader says about the run (see
    /// <see cref="PlayModeNavigator.ScreenAnnouncement" />).</summary>
    public string ScreenAnnouncement => Navigator.ScreenAnnouncement;

    // The navigator's names are the root's bound names: raise them here too,
    // with the two backdrop values that follow the screen.
    private void OnNavigatorPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        OnPropertyChanged(e);
        if (e.PropertyName != nameof(PlayModeNavigator.CurrentScreen)) return;
        OnPropertyChanged(nameof(IsBackdropVisible));
        OnPropertyChanged(nameof(BackdropIntensity));
    }

    // What a screen change DOES; the navigator owns which screen is up.
    private void OnScreenChanged(PlayModeScreen value)
    {
        // Pre-play input signal meter: live only while the Get Ready screen is up
        // (InputSignalProbe says why).
        if (value == PlayModeScreen.TuningCheck && _livePlay != null)
            SignalProbe.Start();
        else
            SignalProbe.Stop();

        // The LAUNCH screen is the app's boot surface (CurrentScreen starts at
        // Start), so this hop runs before the first frame — EnterLaunchScreen
        // publishes only in-memory reads and defers the library scan behind it
        // to DispatcherPriority.Background.
        if (value == PlayModeScreen.Start) LaunchScreen.EnterLaunchScreen();
        // The facts Song Select reads (the verified tuning above all) —
        // recomputed on every entry. Cheap reads, never a scan.
        if (value == PlayModeScreen.SongSelect) LaunchScreen.RefreshFrontDoor();

        // Guided tuning check: live only while the pre-play Tuning-check screen
        // is up. Stop() on every other screen provably parks its poll timer.
        if (value == PlayModeScreen.TuningCheck)
            GetReady.BeginGuidedTuning();
        else
            GuidedTuning.Stop();

        // Dynamic backing mix: follow the streak only while actually playing.
        // Stop() runs on EVERY other screen (pause, results, abort, retry), which
        // is what guarantees the stem is restored on every exit path.
        if (value == PlayModeScreen.Playing)
            GetReady.StartStemDuck();
        else
            _backingMix.StopDuck();
        // Listen-back borrows the master transport. Leaving the screen that
        // offers it (results) must hand the song straight back — most of all
        // before a new run, which would otherwise start on the take.
        if (value != PlayModeScreen.Results)
            _ = ListenBack.StopAsync();
    }

    /// <summary>Latest raw input peak for the menu backdrop's audio-reactive
    /// EQ bars (0.16 5.3) — the SAME non-destructive windowed capture tap the
    /// pre-play signal meter polls (<c>LivePlayViewModel.ReadInputPeak</c>
    /// → <c>IAudioPlaybackService.ReadInputCaptureWindow</c>; no new native
    /// calls, safe alongside detection/tuner consumers). Polled by
    /// <c>MenuBackdropControl</c> at its own throttled tick, ONLY while the
    /// backdrop is live. 0 when Live Play (and thus input capture) is
    /// unavailable — the backdrop then keeps its idle animation.</summary>
    public float ReadBackdropInputPeak() => _livePlay?.ReadInputPeak() ?? 0f;

    public bool IsStartScreen => Navigator.IsStartScreen;
    public bool IsSongSelectScreen => Navigator.IsSongSelectScreen;
    public bool IsTuningCheckScreen => Navigator.IsTuningCheckScreen;
    public bool IsCountdownScreen => Navigator.IsCountdownScreen;
    public bool IsPlayingScreen => Navigator.IsPlayingScreen;
    public bool IsPausedScreen => Navigator.IsPausedScreen;
    public bool IsFailedScreen => Navigator.IsFailedScreen;
    public bool IsResultsScreen => Navigator.IsResultsScreen;

    /// <summary>The ONE animated backdrop renders behind every Play Mode
    /// screen (0.16 visual pass) — except Paused, where the frozen-highway
    /// capture covers the surface anyway (hidden = the control's timer parks,
    /// so the pause menu costs nothing extra).</summary>
    public bool IsBackdropVisible =>
        CurrentScreen is not (PlayModeScreen.Paused or PlayModeScreen.Failed);

    /// <summary>Per-screen backdrop profile: the Start screen runs
    /// the full scene (glows, all particles, audio-reactive EQ bars); every
    /// content screen gets the dimmed Ambient treatment so lists and cards
    /// stay readable. Tuning lives in <see cref="MenuBackdropMath.ProfileFor" />.</summary>
    public MenuBackdropIntensity BackdropIntensity =>
        CurrentScreen is PlayModeScreen.Start
            ? MenuBackdropIntensity.Full
            : MenuBackdropIntensity.Ambient;
}
