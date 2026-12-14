// The shell root: the injected services, the constructor that wires the whole
// shell together and the child view models it exposes. Each other job is a
// collaborator: top-level surfaces (Navigator), the Esc chain, the panel layout
// (Panels), the window chrome (Chrome), the edit commands (EditCommands) and
// playing a song (PlayLaunch).
using DotCharter.Presentation.Contracts.Shell;
using DotCharter.Presentation.Navigation;
using DotCharter.Presentation.Shared;
using DotCharter.Services.Diagnostics;
using DotCharter.Tone.Diagnostics;
using DotCharter.Tone.UI.ViewModels.Shell;
using DotCharter.UI.ViewModels.CommandPalette;
using CommunityToolkit.Mvvm.Input;
using DotCharter.UI.Input;
using DotCharter.UI.ViewModels.Application;
using DotCharter.UI.ViewModels.Editor;
using DotCharter.UI.ViewModels.Panels;
using DotCharter.UI.ViewModels.PlayMode;
using DotCharter.Services.Audio.Coordination;
using DotCharter.Services.Editing.Maintenance;
using DotCharter.Services.Session;

namespace DotCharter.UI.ViewModels.Shell;

public partial class MainWindowViewModel : ViewModelBase, IDisposable, IShortcutCatalog, IShellDestinations
{
    private readonly IUiDispatcher _ui;
    private readonly ChartMaintenanceSet _chartMaintenance;
    private readonly IGlobalEditingCoordinator _globalEditing;
    private readonly IHighwayEditingService _highwayEditing;
    private readonly IAppLogger _logger;
    private readonly ILocalizationService _localization;

    /// <summary>The four file importers' doors; null only where a test builds the shell by hand.</summary>

    private readonly DotCharter.Presentation.Screens.Dialogs.RecoveryLauncher? _recovery;

    /// <summary>Supplies the KNOWN keybinds, i.e. the denominator for "never pressed".</summary>

    private readonly IProjectSessionService _projectSession;

    private readonly ShellEscapeChain _escape;

    public MainWindowViewModel(
        IAppLogger logger,
        IProjectSessionService projectSession,
        ChartMaintenanceSet chartMaintenance,
        DotCharter.Services.Editing.Structure.IStructureGenerationService structureGeneration,
        ProjectState projectState,
        TransportViewModel transport,
        InspectorViewModel inspector,
        ChartEditorViewModel chartEditor,
        SongBrowserViewModel songBrowser,
        AudioPlaybackCoordinator playbackCoordinator,
        ChartKeybindHandler keybindHandler,
        MultiTrackOverlayViewModel multiTrackOverlay,
        IGlobalEditingCoordinator globalEditing,
        IHighwayEditingService highwayEditing,
        IEventEditingService eventEditing,
        IChartPenService pen,
        IAppDialogService dialogs,
        StemMixerViewModel stemMixer,
        StatusBarViewModel statusBar,
        ITimelineInteractionFactory interactionFactory,
        IUiDispatcher ui,
        LivePlayViewModel livePlay,
        SheetMusicPaneViewModel sheetMusicPane,
        PhraseCatalogViewModel phraseCatalog,
        PlayModeViewModel playMode,
        StemSeparationViewModel stemSeparation,
        HelpMenuViewModel help,
        ImportMenuViewModel imports,
        ToneRigViewModel toneRig,
        ExportMenuViewModel export,
        ProjectMenuViewModel project,
        ShellDialogsViewModel shellDialogs,
        DotCharter.Presentation.Shared.SettingsSession? settingsSession = null,
        DotCharter.Presentation.Screens.Dialogs.RecoveryLauncher? recovery = null,
        DotCharter.Services.Gameplay.Profiles.IPlayerProfileService? playerProfiles = null)
    {
        _recovery = recovery;
        var settings = settingsSession ?? new DotCharter.Presentation.Shared.SettingsSession();
        Navigator = new ShellNavigator(settings);
        _logger = logger;
        // The shell's own words come from its status rail's localization rather
        // than a parameter of their own: the shell is over its dependency budget
        // (MainWindowViewModelDependencyBudgetTests), and it is the same instance.
        _localization = statusBar.Localization;
        InteractionFactory = interactionFactory;
        _ui = ui;
        _projectSession = projectSession;
        _chartMaintenance = chartMaintenance;
        _globalEditing = globalEditing;
        _highwayEditing = highwayEditing;
        StemMixer = stemMixer;
        StatusBar = statusBar;
        Chrome = new ShellChromeState(() => Navigator.CurrentSurface, () => IsRunPresenting, Navigator.Show);
        Chrome.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ShellChromeState.ShellContext)) toneRig.SyncRigCloseButton();
        };

        ProjectState = projectState;
        Transport = transport;
        LivePlay = livePlay;
        Inspector = inspector;
        ChartEditor = chartEditor;
        SongBrowser = songBrowser;
        SheetMusicPane = sheetMusicPane;
        PhraseCatalog = phraseCatalog;
        SongSummary = new EditorSongSummary(projectState, _localization);
        ProjectState.PropertyChanged += (_, e) =>
        {
            // Forward the ORIGINAL args object: ProjectState raises its 60 Hz
            // CurrentTimeMs with a cached PropertyChangedEventArgs, and the
            // string overload would allocate a fresh instance per raise,
            // undoing that optimization at playback rate.
            OnPropertyChanged(e);
            if (e.PropertyName is nameof(ProjectState.ActiveArrangement) or nameof(ProjectState.ActiveProject))
                OnActiveChartChanged();
        };
        // Title-bar dirty marker: the session derives dirty from the undo
        // history, so this fires on the UI thread (edits are UI-driven).
        // StatusBar carries the visible dot (title-bar context + status rail);
        // WindowTitle carries the taskbar/alt-tab asterisk.
        StatusBar.DirtyStateSource = () => _projectSession.IsProjectDirty;
        StatusBar.RefreshDirtyState();
        StatusBar.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(StatusBar.ProjectName)) OnPropertyChanged(nameof(WindowTitle));
        };
        // The Lock beat map checkmark: an applied proposal (lockBeatMap) or its undo changes the flag through the history.
        TempoMap = new(chartMaintenance.Tempo, projectState, _localization);
        ChordTools = new(chartMaintenance.Chords, projectState, _localization);
        chartEditor.HistoryChanged += TempoMap.RefreshBeatMapLock;
        _projectSession.ProjectDirtyChanged += () =>
        {
            OnPropertyChanged(nameof(WindowTitle));
            OnPropertyChanged(nameof(IsProjectDirty));
            StatusBar.RefreshDirtyState();
        };
        // The status rail's chips show the CURRENT chart's lint issues and ride the inspector's own
        // 150 ms cadence (IssueSummary, re-announced by each debounced RecomputeIssues). They open the
        // Issues tab (IssuesDoors: Findings; the quality report and the EOF export's Show open their own sections).
        var issuesDoors = new IssuesDoors(Inspector, ShowInspectorOnChart);
        StatusBar.OpenChartIssues = issuesDoors.Findings;


        Inspector.Issues.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(Editor.Inspector.InspectorIssuesViewModel.IssueSummary)) ShowChartIssueCounts();
        };

        SongBrowser.SongLoaded += () => Navigator.Show(ShellDestination.Chart);
        PlayMode = playMode;
        StemSeparation = stemSeparation;
        StemSeparation.StemsApplied += OnStemsApplied;
        Help = help;
        Imports = imports;
        ToneRig = toneRig;
        Export = export;
        Project = project;
        Project.ProjectOpened += OnProjectOpened;
        EditCommands = new EditorCommands(
            new EditorCommandServices(chartMaintenance, structureGeneration, globalEditing, eventEditing, _localization, logger),
            new EditorCommandSurfaces(projectState, chartEditor, transport, shellDialogs, imports, project),
            AdjustSelectionLength);
        ShellDialogs = shellDialogs;
        ShellDialogs.ShowChartIssues = issuesDoors.Project;
        ToneRig.ShellChromeVisibleSource = () => Chrome.IsShellChromeVisible;
        ToneRig.OpenSettingsRequested += Navigator.OpenSettings;
        Help.CommandUsageIds = () => CommandCatalog.Build(this, _localization).Select(c => c.UsageId);
        PlaybackCoordinator = playbackCoordinator;
        KeybindHandler = keybindHandler;
        MultiTrackOverlay = multiTrackOverlay;
        Dialogs = dialogs;

        WireNavigator();

        // View ▸ Reset Layout (also in the command palette) discards a
        // hand-tuned layout — splitters, every floated pane, both pop-out
        // windows and the persisted DockLayout — on one click, with no undo.
        // A menu verb takes the app-wide modal prompt; see ConfirmLayoutResetAsync.
        _projectSession.Initialize();
        // The layout restores the persisted minimap and side-inspector preferences,
        // so it is built AFTER Initialize, which is what loads the config.
        Panels = new EditorPanelLayout(
            new EditorPanelInputs(() => AppConfig, SaveAppConfig, () => IsChartEditorVisible, () => LivePlay.IsActive),
            OnGameplayPresentationChanged, tab => Inspector.SelectedTabIndex = tab, PhraseCatalog.RequestFocusSearch)
        {
            ConfirmLayoutResetAsync = () => Dialogs.Message.ShowAsync(
                _localization["ResetLayout_ConfirmTitle"],
                _localization["ResetLayout_ConfirmMessage"],
                MessageDialogKind.Warning,
                confirmation: true)
        };
        Inspector.SoundV2.FollowDock(Panels.SideInspector);
        PlayLaunch = new PlayModeLaunch(Navigator, playMode.Run,
            new PlayModeLaunchSteps(playMode.LaunchScreen.OpenSongAsync, stemSeparation.SeparateStemsAsync,
                playMode.GetReady.RefreshStemAvailability, EndLiveRun),
            Panels, logger);
        _escape = new ShellEscapeChain(
            new ShellEscapeLayers(Dialogs, settings, toneRig, playMode, shellDialogs, pen, chartEditor),
            Navigator, Panels, logger);
        TabMenu = new(this);
        WirePlayModeRequests();
        // Crash recovery: leftover autosave snapshots mean the previous
        // session died mid-edit. Checked at background priority so it runs
        // after the startup project reload (queued above by Initialize) has
        // been dispatched — the dialog overlays the shell while/after the
        // last project loads underneath.
        _ui.Post(() => _recovery?.OpenIfPending());
        // First run: the onboarding wizard, on the same deferred hook, so the
        // shell's first frame paints before its view is materialized. It opens
        // exactly until AppConfig.OnboardingCompleted is set (Finish or dismiss).
        _ui.Post(() => Dialogs.Onboarding.OpenAtStartupIfNeeded());
        _logger.Info(AppLogCategory.Application,
            $"Main window view model initialized. Last project path='{AppConfig.LastProjectPath}'.");
        KeybindHandler.Register(() => ProjectState.Keybinds.ClearSelection, HandleEscapeKey);
        KeybindHandler.RefreshBinds();

        // Command palette (Ctrl+Shift+P): its catalogue is a lazy provider so it
        // captures the fully-constructed shell + current keybinds at open time.
        CommandPalette = new CommandPaletteViewModel(
            () => ViewModels.CommandPalette.CommandCatalog.Build(this, _localization),
            _localization,
            action => Avalonia.Threading.Dispatcher.UIThread.Post(
                action, Avalonia.Threading.DispatcherPriority.Background));

        // A Player boots on Play Mode's Start screen (its CurrentScreen starts
        // there), and its Start leads on to Home. The last project still loads underneath, so
        // switching to the editor is instant. AppConfig.StartupScreen (Charter →
        // editor, Player → Play Mode), read through the one router.
        switch (StartupRouting.SurfaceFor(AppConfig, playerProfiles?.Profiles.Count ?? 1))
        {
            case StartupSurface.Start:
                Navigator.Show(ShellDestination.Play);
                break;
            case StartupSurface.Home:
                Chrome.ShellContext = ShellContext.Playing;
                Navigator.Show(ShellDestination.Home);
                break;
        }
    }

    /// <summary>Play Mode's and a run's requests for another surface, the pause, the tuner and the backing-track stems.</summary>
    private void WirePlayModeRequests()
    {
        PlayMode.ExitToEditorRequested += PlayLaunch.ShowEditor;
        // Start's button, Esc on Song Select and the pause menu's Home all
        // land on Home, which took the retired Play Mode menu's place.
        PlayMode.HomeRequested += PlayLaunch.GoHome;
        PlayMode.ShowEditorSurfaceRequested += PlayLaunch.ShowEditorSurface;
        PlayMode.ShowPlayModeSurfaceRequested += PlayLaunch.ShowPlayModeSurface;
        PlayMode.RiffRepeaterRequested += () => Panels.ShowPracticeToolsInGameplay = true;
        PlayMode.ShowPauseSurfaceRequested += PlayLaunch.ShowPauseSurface;
        PlayMode.OpenSettingsRequested += Navigator.OpenSettings;
        // Get Ready's "T TUNER" hint. The dialog is the shell's, so the screen
        // asks rather than reaching across — the same shape as the stem-
        // separation request below.
        PlayMode.GetReady.TunerRequested += () => ShellDialogs.OpenTunerCommand.Execute(null);
        PlayMode.GetReady.StemSeparationRequested += PlayLaunch.OnStemSeparationRequested;
        LivePlay.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(LivePlayViewModel.IsActive)) return;
            // Run over: the riff-repeater strip doesn't leak into the next one.
            Panels.OnLivePlayActiveChanged();
        };
        // Speed ladder steps go through the transport so its speed slider,
        // the engine and the practice session stay one value.
        LivePlay.PlaybackSpeedChangeRequested += speed => Transport.PlaybackSpeed = speed;
    }

    /// <summary>The navigator's switches reach the shell's surfaces, and its flags reach the window's bindings.</summary>
    private void WireNavigator()
    {
        Navigator.SurfaceChanged += OnSurfaceChanged;
        Navigator.SettingsClosed += OnSettingsClosed;
        Navigator.LibraryReopened += () => _ = SongBrowser.Activate();
        Navigator.PropertyChanged += (_, e) => OnPropertyChanged(
            e.PropertyName == nameof(ShellNavigator.SelectedTabIndex) ? nameof(SelectedMainTabIndex) : e.PropertyName);
    }

    /// <summary>The status rail's chips: the current chart's lint issues, important ones apart.</summary>
    private void ShowChartIssueCounts()
    {
        var important = 0;
        var warnings = 0;
        foreach (var issue in Inspector.Issues.Items)
        {
            if (issue.Severity == ArrangementIssueSeverity.Important) important++;
            else warnings++;
        }

        StatusBar.SetChartIssueCounts(important, warnings);
    }

    private bool IsRunPresenting => Panels.IsGameplayPresentation;

    private void ShowInspectorOnChart()
    {
        Navigator.Show(ShellDestination.Chart);
        Panels.IsInspectorVisible = true;
    }

    public StemMixerViewModel StemMixer { get; }
    public StatusBarViewModel StatusBar { get; }

    public SheetMusicPaneViewModel SheetMusicPane { get; }

    /// <summary>The named phrase catalog pane (EOF's fret catalog).</summary>
    public PhraseCatalogViewModel PhraseCatalog { get; }

    public DotCharter.Presentation.Screens.Editor.StringOrderToggle StringOrder => _stringOrder ??= new(ProjectState, _projectSession);

    private DotCharter.Presentation.Screens.Editor.StringOrderToggle? _stringOrder;

    // Seams for view code-behind that cannot take constructor injection
    // (views are created from XAML): timeline input glue and input logging
    // reach their services through here instead of the static container.
    public ITimelineInteractionFactory InteractionFactory { get; }
    public IAppLogger Logger => _logger;

    public ProjectState ProjectState { get; }
    public TransportViewModel Transport { get; }
    public LivePlayViewModel LivePlay { get; }
    public InspectorViewModel Inspector { get; }
    public InspectorTabMenu TabMenu { get; }
    public ChartEditorViewModel ChartEditor { get; }

    /// <summary>
    ///     The two editing services, exposed for <c>CommandCatalog</c> only.
    ///     <para>
    ///         The palette must not wrap ONLY what hangs off this view model, or
    ///         ~45 editing verbs — every technique toggle, the fret/string
    ///         nudges, the fingering keys, double/half time — would have no palette
    ///         entry at all and several would be reachable by keybind alone. They are
    ///         <c>internal</c> rather than public because the palette is the one
    ///         legitimate consumer; a view that wants to edit goes through a
    ///         command on this view model like everything else.
    ///     </para>
    /// </summary>
    internal IHighwayEditingService HighwayEditing => _highwayEditing;

    /// <inheritdoc cref="HighwayEditing" />
    internal IGlobalEditingCoordinator GlobalEditing => _globalEditing;
    /// <summary>The taskbar and alt-tab caption: the song, then the app, as the status
    /// rail names it (not the arrangement, which read "DotCharter - Combo").</summary>
    public string WindowTitle => WindowTitleComposer.Compose(StatusBar.ProjectName, _projectSession.IsProjectDirty);

    /// <summary>The empty editor's launch card and the song map's caption.</summary>
    public EditorSongSummary SongSummary { get; }

    /// <summary>The editor's panes: which are up, where the Inspector sits, and the gameplay presentation.</summary>
    public EditorPanelLayout Panels { get; }

    /// <summary>The window's chrome: title bar and rail, back bar, caption and the top row's height.</summary>
    public ShellChromeState Chrome { get; }

    /// <summary>The Edit and Tools menus' chart verbs, their keybinds and their palette entries.</summary>
    public EditorCommands EditCommands { get; }

    public SelectionEditsViewModel SelectionEdits => ShellDialogs.SelectionEdits;

    /// <summary>Why a selection-dependent editing verb is unavailable: menu tooltips, palette subtitles, blocked-key message.</summary>
    public EditingAvailability EditingAvailability => _editingAvailability ??=
        new EditingAvailability(ChartEditor.Selection, ProjectState, _localization);

    private EditingAvailability? _editingAvailability;
    private FhpGenerationViewModel? _fhpGeneration;

    /// <summary>The FHP generators (menu and palette).</summary>
    public FhpGenerationViewModel FhpGeneration => _fhpGeneration ??= new(_chartMaintenance.Generation, EditingAvailability, ProjectState, _localization);
    private TimeNudgeViewModel? _timeNudge;

    /// <summary>Nudging the selection earlier or later in time: the menu, the palette and the keys.</summary>
    public TimeNudgeViewModel TimeNudge => _timeNudge ??= new TimeNudgeViewModel(
        _highwayEditing, ChartEditor.Selection, Transport, ProjectState, _localization);

    // Increase / Decrease length: the target is chosen by TimelineWheelAdjuster.ApplyToSelection
    // (selected sounds, then hand shapes, then the lyric).
    private TimelineWheelAdjuster? _lengthAdjuster;

    private bool AdjustSelectionLength(int deltaSteps)
    {
        _lengthAdjuster ??= InteractionFactory.CreateWheelAdjuster();
        return _lengthAdjuster.ApplyToSelection(this, deltaSteps) == WheelAdjustmentResult.Changed;
    }

    /// <summary>A run starts or ends presenting: the highway takes Play Mode's String order, and a run is Playing.</summary>
    private void OnGameplayPresentationChanged(bool value)
    {
        ProjectState.GameplayPresentation = value;
        if (value) Chrome.ShellContext = ShellContext.Playing;
        ToneRig.SyncRigCloseButton();
        Chrome.Refresh();
    }
    /// <summary>The Tempo map menu's beat verbs and the Lock beat map checkmark.</summary>
    public DotCharter.Presentation.Screens.Editor.TempoMapToolsViewModel TempoMap { get; }

    /// <summary>The chord verbs of the Edit, Tools and Arrangement menus, the keys and the palette.</summary>
    public DotCharter.Presentation.Screens.Editor.ChordToolsViewModel ChordTools { get; }

    // IShellDestinations: Presentation's navigation seam, routed through the navigator.
    private void OnProjectOpened() => PlayLaunch.ShowEditorForProjectOpen();

    public void Go(ShellDestination destination)
    {
        // Home's Play opens the song library: Start is behind Home, not ahead of it.
        if (destination == ShellDestination.Play && PlayMode.IsStartScreen)
            PlayMode.LaunchScreen.OpenSongSelectCommand.Execute(null);

        Navigator.Show(destination);
    }

    public void OpenRig() => ToneRig.IsPedalboardOpen = true;

    public Task PlaySongAsync(string songKey, string arrangementName) => PlayLaunch.PlaySongAsync(songKey, arrangementName);

    public void OpenCommandPalette() => CommandPalette.Open();

    public string ActiveArrangementName => ChartEditor.ActiveArrangement?.Name ?? "—";

    private void OnActiveChartChanged() => OnPropertyChanged(nameof(ActiveArrangementName));
    public SongBrowserViewModel SongBrowser { get; }
    public AudioPlaybackCoordinator PlaybackCoordinator { get; }
    public ChartKeybindHandler KeybindHandler { get; }
    public MultiTrackOverlayViewModel MultiTrackOverlay { get; }
    public IAppDialogService Dialogs { get; }

    /// <summary>The top-level surface; the six members below forward it for the window's bindings.</summary>
    public ShellNavigator Navigator { get; }

    public int SelectedMainTabIndex
    {
        get => Navigator.SelectedTabIndex;
        set => Navigator.SelectedTabIndex = value;
    }

    public bool IsChartEditorVisible => Navigator.IsChartEditorVisible;
    public bool IsSongBrowserVisible => Navigator.IsSongBrowserVisible;
    public bool IsSettingsVisible => Navigator.IsSettingsVisible;
    public bool IsPlayModeVisible => Navigator.IsPlayModeVisible;
    public bool IsHomeVisible => Navigator.IsHomeVisible;

    /// <summary>Playing a song: Play Mode's surfaces, the backing-track stems and the HUD's pause and end.</summary>
    public PlayModeLaunch PlayLaunch { get; }

    public PlayModeViewModel PlayMode { get; }

    /// <summary>Tools ▸ Separate Stems and Play Mode's backing-track setup.</summary>
    public StemSeparationViewModel StemSeparation { get; }

    /// <summary>The Help menu: About, Session Health, the licence, updates, usage.</summary>
    public HelpMenuViewModel Help { get; }

    /// <summary>File ▸ New project and the imports.</summary>
    public ImportMenuViewModel Imports { get; }

    /// <summary>The editor's guitar-tone surfaces: the Amp &amp; FX rig overlay,
    /// Preview tones, the Tools popover's tuner readout and Generate Rocksmith tones.</summary>
    public ToneRigViewModel ToneRig { get; }

    /// <summary>File ▸ Export (Guitar Pro, Editor on Fire, sheet PDF) and the highway screenshot.</summary>
    public ExportMenuViewModel Export { get; }

    /// <summary>Open / save / attach audio, Open Recent, the file-drop funnel and the
    /// arrangement and vocal-track new/delete rows.</summary>
    public ProjectMenuViewModel Project { get; }

    /// <summary>The menu, palette and editor-tool doors onto the hosted dialogs.</summary>
    public ShellDialogsViewModel ShellDialogs { get; }

    /// <summary>True while the session holds edits not yet on disk. The
    /// window-close path gates on this (see MainWindow.OnClosing).</summary>
    public bool IsProjectDirty => _projectSession.IsProjectDirty;

    /// <summary>Raised by <see cref="ExitApplication" />; MainWindow answers it
    /// with <c>Close()</c> so File ▸ Exit runs the SAME path as the caption
    /// button — the unsaved-changes gate in <c>OnClosing</c> included. Never
    /// call <c>AppShutdown.TerminateNow</c> from here: that skips the gate.</summary>
    public event Action? ExitRequested;

    private void OnStemsApplied() => Panels.IsStemMixerVisible = true;

    /// <summary>The Ctrl+Shift+P command palette. Its catalogue is rebuilt from
    /// this shell each time it opens (see <see cref="ViewModels.CommandPalette.CommandCatalog" />), so the
    /// listed shortcuts and enabled state always reflect the current keybinds.</summary>
    public CommandPaletteViewModel CommandPalette { get; }

    /// <summary>Help ▸ Keyboard shortcuts' list: every bound command, read from the palette catalog
    /// at the moment the dialog opens.</summary>
    public IReadOnlyList<ShortcutEntry> CurrentShortcuts() => ShortcutEntries.From(CommandCatalog.Build(this, _localization), _localization);

    public AppConfig AppConfig => _projectSession.AppConfig;

    public void Dispose()
    {
        Navigator.Dispose();
        StemSeparation.StemsApplied -= OnStemsApplied;
        ToneRig.OpenSettingsRequested -= Navigator.OpenSettings;
        Project.ProjectOpened -= OnProjectOpened;
        ToneRig.Dispose();
        Project.Dispose();
        _projectSession.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <summary>The Esc key everywhere in the window; see <see cref="ShellEscapeChain" />.</summary>
    public void HandleEscapeKey() => _escape.HandleEscapeKey();

    public void LoadAppConfig() => _projectSession.LoadAppConfig();

    public void SaveAppConfig() => _projectSession.SaveAppConfig();

    public void SeekTo(double timeMs)
    {
        _logger.Trace(AppLogCategory.Input, $"Seek requested to {timeMs:0.###} ms.");
        Transport.SeekTo(timeMs);
    }

    public void FreeAudio() => _projectSession.FreeAudio();

    public string[] GetTuningNames(int stringCount, int[] offsets) => TuningUtilities.GetTuningNames(stringCount, offsets);

    private void OnSurfaceChanged(ShellDestination surface)
    {
        var value = ShellTabs.TabOf(surface);
        Chrome.TrackSurface();
        ToneRig.SyncRigCloseButton();
        Panels.OnSurfaceChanged();
        StatusBar.IsEditorSurface = value == ShellTabs.Chart;

        // The tone preview belongs to the chart editor; a chart synth that is still
        // on takes the chart's tones back when the editor is.
        if (value != ShellTabs.Chart) ToneRig.StopTonePreviewOutsideTheEditor();
        else ToneRig.ResumeTonePreviewInTheEditor();

        // The navigator opens and closes the settings session after this
        // (ShellNavigator.OnSelectedTabIndexChanged).
        if (value == ShellTabs.Library)
        {
            // Defer scan/config-load so the visibility flip paints first.
            _ui.Post(() => _ = SongBrowser.Activate());
        }

        // Leaving the chart editor - for the game shell (menu / song select), the
        // Library, Home or Settings - must not leave the editor's song playing in
        // the background: the chart synth would go on sounding through a rig
        // the editor has just handed back (StopTonePreviewOutsideTheEditor above).
        // Active gameplay drives the transport itself (its pause surface also lands
        // on the Play Mode tab), so only pause when no run is in progress.
        //
        // The `IsPlaying` guard is load-bearing at STARTUP, not a micro-opt:
        // AppConfig.StartInPlayMode makes this the boot tab, so the shell's own
        // constructor lands here — and Pause() reaches into the native engine
        // (stem transports, scheduled clicks, MIDI all-notes-off) while
        // ProjectSessionService.Initialize is still bringing that engine up on a
        // worker thread. Measured 48 ms on a warm device and ~265 ms while the
        // engine was mid-open, paid on the UI thread before the window exists.
        // Pausing a transport that was never started is a no-op by definition,
        // so the guard costs nothing and skips the whole native round-trip.
        if (value != ShellTabs.Chart && !LivePlay.IsActive && Transport.IsPlaying)
            Transport.PauseCommand.Execute(null);
    }

    /// <summary>Settings closed from inside: the inspector rereads what the page may have changed.</summary>
    private void OnSettingsClosed()
    {
        Inspector.Queue.MarkStale();
        if (Inspector.IsSoundTabSelected) Inspector.Queue.EnsureCurrent();
    }

    // `ShowChartEditorCommand` is DELETED (0.58). Its two siblings above and
    // below ARE bound (File menu entries); this one never was, because the editor
    // is reached by the `MainNavSwitcher` segmented control, whose first
    // RadioButton writes `SelectedMainTabIndex` two-way through
    // `IntEqualsConverter`. Only tests invoked it, which is exactly the shape the
    // reachability lint exists to flag — they set the property directly now.

    /// <summary>File ▸ Exit. The menu row must carry a command, not only an "Alt+F4" gesture LABEL:
    /// a label alone does nothing when clicked.</summary>
    [RelayCommand]
    private void ExitApplication() => ExitRequested?.Invoke();

    /// <summary>The end of a run the HUD asks for: the live run stops, then the transport.</summary>
    private void EndLiveRun()
    {
        LivePlay.IsActive = false;
        Transport.StopCommand.Execute(null);
    }

    // There is no `RequestApplicationExit`: a seam like that would be DEAD but
    // read as a live feature (the window assigned it `Close`, its own doc
    // claimed HandleEscapeKey invoked it, and nothing ever did). It would be the
    // leftover of an Esc-quits-the-app behaviour, which is deliberately absent
    // along with the launch footer's "ESC QUIT" hint — `LaunchScreenTests`
    // FAILS if the Esc chain quits or if the hint comes back. The app has one
    // exit seam and it is `ExitRequested` (File ▸ Exit and the palette's
    // `file.exit`, both landing on `MainWindow.Close()` so `OnClosing`'s
    // unsaved-changes gate runs). Do not reintroduce a second one; wire a new
    // quit entry point to `ExitApplicationCommand` instead.
    // Pinned by `UI/ExitCommandWiringTests.TheShellHasExactlyOneApplicationExitSeam`.
}
