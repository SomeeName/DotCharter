using System.Diagnostics;
using DotCharter.Services.Audio.SilentTransport;
using DotCharter.Services.Audio.Waveform;
using DotCharter.Services.Diagnostics;
using DotCharter.Services.Export;
using DotCharter.Services.Import.Audio;
using DotCharter.Services.Audio.Coordination;
using DotCharter.Services.Audio.Dsp.Tones;
using DotCharter.Services.Editing;
using DotCharter.Services.Infrastructure.Recovery;
using DotCharter.Services.Editing.Tempo;
using DotCharter.Services.Infrastructure.Documents;
using DotCharter.Services.Package.DcSong;
using DotCharter.Services.Parsing.Rscp;
using DotCharter.Services.Library.Cache;
using DotCharter.Services.State;
using DotCharter.Services.State.Checkpoints;
using DotCharter.Localization;
using DotCharter.Tone.Diagnostics;

namespace DotCharter.Services.Session;

public sealed class ProjectSessionService : IProjectSessionService, IProjectSaveHost
{
    private readonly IAudioPlaybackService _audioService;
    private readonly IChartEditorSurface _chartEditor;
    private readonly IConfigurationService _configService;
    private readonly ICrashRecoveryService _crashRecovery;
    private readonly IAppLogger _logger;
    private readonly ProjectState _projectState;
    private readonly IFileStorageService _storageService;
    private readonly ProjectDirtyTracker _dirtyTracker;

    /// <summary>The app-wide "MessageBox". Confirms REPLACING a project's
    /// existing audio; the saver uses it as the surface a FAILED SAVE cannot be
    /// missed on.
    /// Optional so a host that never registers it (tests) simply skips it
    /// instead of failing composition.</summary>
    private readonly IMessagePrompt? _messageDialog;

    /// <summary>The UI thread: the status messages a worker reports and the
    /// startup reload. The save and the auto-backup tick reach it through their
    /// own collaborators.</summary>
    private readonly IUiDispatcher _uiDispatcher;
    private readonly ILocalizationService _localization;

    private readonly AppConfigStore _config;
    private readonly SessionGenerations _gen = new();
    private readonly ProjectAudioLoader _audioLoader;
    private readonly ProjectOpener _opener;
    private readonly DetachedCompanionBuilder _detachedCompanions;
    private readonly SilentTransportSession _silentTransport;
    private readonly ProjectAutoBackup _autoBackup;

    public ProjectSessionService(
        IAudioPlaybackService audioService,
        IConfigurationService configService,
        IAppLogger logger,
        IFileStorageService storageService,
        IProjectDocumentService documentService,
        ProjectState projectState,
        IEditorTransport transport,
        IChartEditorSurface chartEditor,
        ITempoService tempoService,
        ICrashRecoveryService crashRecovery,
        IHistoryService historyService,
        ISaveCompanionService saveCompanions,
        IUiDispatcher uiDispatcher,
        ILocalizationService localization,
        IProjectPathRekey pathRekey,
        WaveformDiskCache? waveformCache = null,
        SilentAudioTrack? silentAudio = null,
        IMessagePrompt? messageDialog = null,
        IStatusBarService? statusBar = null,
        SongToneEditStore? songToneEdits = null,
        ICheckpointService? checkpoints = null,
        LibraryDeviceRateAudio? deviceRateAudio = null,
        ProjectViewMemory? viewMemory = null,
        AppConfigStore? appConfig = null)
    {
        _config = appConfig ?? new AppConfigStore(configService, logger);
        _uiDispatcher = uiDispatcher;
        _localization = localization;
        _audioService = audioService;
        _configService = configService;
        _logger = logger;
        _storageService = storageService;
        _projectState = projectState;
        _chartEditor = chartEditor;
        _crashRecovery = crashRecovery;
        _silentTransport = new SilentTransportSession(audioService, projectState, transport, logger,
            silentAudio ?? new SilentAudioTrack(logger), historyService, length => _audioLoader!.GrowSilentAudioAsync(length));
        _audioLoader = new ProjectAudioLoader(audioService, projectState, transport, chartEditor, tempoService, logger, localization,
            uiDispatcher, waveformCache, deviceRateAudio, _silentTransport, _gen);
        _messageDialog = messageDialog;
        _detachedCompanions = new DetachedCompanionBuilder(saveCompanions, documentService, uiDispatcher, projectState, logger, _localization, statusBar,
            () => _configService.LoadAppConfig().ExportAutoVolumeTargetLufs);

        // Dirty state rides the SAME change signal the crash-recovery
        // scheduler uses (the undo history) — no parallel mutation tracking.
        _dirtyTracker = new ProjectDirtyTracker(historyService);
        _projectState.ProjectChanged += MarkProjectDirty;
        _autoBackup = new ProjectAutoBackup(configService, _dirtyTracker, documentService, projectState, transport,
            chartEditor, uiDispatcher, logger, _localization);
        Saver = new ProjectSaver(configService, documentService, crashRecovery, storageService,
            projectState, transport, chartEditor, _dirtyTracker, _detachedCompanions, uiDispatcher, logger,
            _localization, messageDialog, statusBar, this, songToneEdits ?? SongToneEditStore.Default, pathRekey, checkpoints);
        _dirtyTracker.IsDirtyChanged += () => ProjectDirtyChanged?.Invoke();
        _opener = new ProjectOpener(audioService, chartEditor, configService, crashRecovery, documentService, logger, projectState,
            storageService, transport, _dirtyTracker, statusBar, localization, _detachedCompanions, _autoBackup, viewMemory, _config,
            _audioLoader, _gen, MayReplaceOpenProjectAsync, AttachAudioAsync, () => SongPackageOpened?.Invoke());
        // …but the history is not the ONLY change signal, and crash recovery only
        // had that one. Attaching or replacing the song audio, a checkpoint
        // restore, a recovery restore and the new-project wizard all go through
        // MarkDirty, and none of them ever armed a snapshot: the app knew the
        // project was dirty and still had nothing to recover from a crash.
        _dirtyTracker.DirtyMarked += _crashRecovery.NotifyProjectChanged;
        // …and the mirror, which is what actually stops the false prompts. Every
        // replace path ends in MarkClean ("what is in memory is what a fresh load
        // produces"), but only THIS file's open funnel told the recovery service
        // so. The library/PSARC load — the one Play Mode's song select drives —
        // left the scheduler armed by the HistoryChanged that
        // ApplyProject(resetHistory: true) raises, and the outgoing project's
        // snapshot in place. Wiring the declaration itself covers every path at
        // once instead of one call site at a time.
        _dirtyTracker.CleanMarked += _crashRecovery.NotifyProjectSwitched;
        // A change SIGNAL is not a change. The scheduler cannot tell the two
        // apart, so give it the project's own dirty flag as the final gate — see
        // ICrashRecoveryService.HasUnsavedChanges.
        _crashRecovery.HasUnsavedChanges = () => _dirtyTracker.IsDirty;
    }

    public AppConfig AppConfig => _config.AppConfig;

    public bool IsProjectDirty => _dirtyTracker.IsDirty;

    /// <summary>The save pipeline; internal so tests can drive its phases directly.</summary>
    internal ProjectSaver Saver { get; }

    /// <inheritdoc />
    public string LoadedChartName => _projectState.ActiveProject is { } project
        ? ProjectDisplayName.For(_projectState.CurrentProjectPath, project.Chart)
        : "";

    /// <inheritdoc />
    public Func<Task<bool>>? ConfirmDiscardAsync { get; set; }

    /// <summary>
    ///     True when the caller may replace the open project. Clean sessions and
    ///     hosts with no prompt wired never ask. A pending draft is applied first, so it counts; a staged draft that
    ///     only its own Apply writes counts too.
    /// </summary>
    public Task<bool> MayReplaceOpenProjectAsync() => ShouldProceedAsync(HasUnsavedWork(), ConfirmDiscardAsync);

    /// <inheritdoc />
    public bool HasUnsavedWork()
    {
        _chartEditor.CommitPendingEdits();
        return IsProjectDirty || _chartEditor.HasPendingDrafts;
    }

    /// <inheritdoc />
    public void MarkProjectClean() => _dirtyTracker.MarkClean();

    /// <inheritdoc />
    public void MarkProjectDirty() => _dirtyTracker.MarkDirty();

    /// <summary>
    ///     The rule itself, pure so it can be tested without constructing a whole
    ///     session. A clean project never interrupts the user; a host with no
    ///     prompt wired (tests, headless) behaves exactly as it did before rather
    ///     than silently refusing every open.
    /// </summary>
    internal static async Task<bool> ShouldProceedAsync(bool isDirty, Func<Task<bool>>? confirm)
    {
        if (!isDirty || confirm == null) return true;
        return await confirm();
    }

    public event Action? ProjectDirtyChanged;

    /// <inheritdoc />
    public event Action? RecentProjectsChanged
    {
        add => _config.RecentProjects.Changed += value;
        remove => _config.RecentProjects.Changed -= value;
    }

    public event Action? SongPackageOpened;

    /// <inheritdoc />
    public IReadOnlyList<RecentProjectEntry> GetRecentProjects() => _config.RecentProjects.Get();

    /// <inheritdoc />
    public IReadOnlyList<RecentProjectEntry> GetRecentProjectsUnverified() => _config.RecentProjects.GetUnverified();

    /// <inheritdoc />
    public Task<IReadOnlyList<RecentProjectEntry>> GetRecentProjectsAsync() => _config.RecentProjects.GetAsync();

    public void Initialize()
    {
        LoadAppConfig();
        _autoBackup.Start();
        // Crash snapshots complement the zip auto-backups: a single frequently
        // refreshed "work since the last save" copy whose presence at the next
        // startup means this session died mid-edit.
        _crashRecovery.Start();
        var audioReady = InitializeAudioEngineAsync();
        // NO file-system probe here. This runs inside MainWindowViewModel's
        // constructor — the vmGraph= startup phase, on the UI thread, before the
        // window exists — and the last project can live on a spun-down HDD: one
        // R2R boot read vmGraph=336 ms against 45 ms for every other, with the
        // whole gap between "Initializing audio engine" and the view model's
        // "initialized" line, i.e. this File.Exists. The existence check moves
        // into the queued reload, onto a worker, after first paint. An empty path
        // still gets the default project synchronously (no I/O to wait for); a
        // MISSING file gets it from the reload, which leaves the first frame in the
        // same not-yet-loaded state a present file always has.
        if (string.IsNullOrEmpty(AppConfig.LastProjectPath))
        {
            InitializeDefaultProject();
            return;
        }

        QueueStartupProjectReload(AppConfig.LastProjectPath, audioReady);
    }

    /// <summary>
    ///     Whether the startup project still exists. A seam so a test can count
    ///     the probe and see WHICH thread it runs on; production is
    ///     <see cref="File.Exists(string)" />, called from a worker.
    /// </summary>
    internal Func<string, bool> StartupProjectExists { get; init; } = File.Exists;

    public void Dispose()
    {
        if (_gen.Disposed) return;
        _gen.Disposed = true;
        _projectState.ProjectChanged -= MarkProjectDirty;

        try
        {
            // Clean (disposed, not hard-killed) shutdown: leave no crash
            // evidence behind. A crash never reaches this line, which is
            // exactly what makes a leftover snapshot meaningful at startup.
            // NOTE: while the shutdown path hard-terminates (TerminateNow),
            // this may not run — save + project switch are the reliable
            // delete points. A snapshot surviving a close-without-saving is
            // offered for recovery next launch, which errs on the side of
            // never losing work.
            _crashRecovery.NotifyCleanShutdown();
            _crashRecovery.Dispose();
            _dirtyTracker.Dispose();
            _silentTransport.Stop();
            _autoBackup.Dispose();

            _detachedCompanions.Stop();

            _audioService.Dispose();
            _logger.Info(AppLogCategory.Application, "Audio service shut down during project session disposal.");
        }
        catch (Exception ex)
        {
            _logger.Error(AppLogCategory.Application, "Project session disposal failed while shutting down audio.", ex);
            Debug.WriteLine($"Error during ProjectSessionService disposal: {ex.Message}");
        }
    }


    public void LoadAppConfig() => _config.Load();

    public void SaveAppConfig() => _config.Save();

    public Task LoadFile(string filePath) => _opener.LoadFile(filePath);

    public Task LoadAudioFile(string filePath, bool generateBeats = true, bool preferMemoryPlayback = false)
        => _audioLoader.LoadAudioFile(filePath, generateBeats, preferMemoryPlayback);

    /// <inheritdoc />
    public Task LoadSilentTransportAsync(double projectLengthMs) => _audioLoader.LoadSilentTransportAsync(projectLengthMs);

    internal bool IsRecoverySnapshotPath(string filePath) => _opener.IsRecoverySnapshotPath(filePath);

    /// <summary>Test seam: runs as a load starts waiting for its waveform.</summary>
    internal Action? AwaitingWaveformForTesting
    {
        get => _audioLoader.AwaitingWaveformForTesting;
        set => _audioLoader.AwaitingWaveformForTesting = value;
    }

    public void FreeAudio()
    {
        _gen.LastFreeAudio = Interlocked.Increment(ref _gen.AudioLoad);
        Interlocked.Increment(ref _gen.ProjectOpen);
        _silentTransport.Stop();
        _projectState.WaveformData = WaveformSamples.Empty;
        _projectState.TotalAudioLengthMs = 0;
        _logger.Info(AppLogCategory.Audio, "FreeAudio requested.");
        _ = _audioLoader.ClearAudioAsync(_gen.LastFreeAudio);
    }

    public void DrainSaveCompanions() => _detachedCompanions.Stop();

    public async Task ReloadProjectAudioAsync()
    {
        if (_projectState.ActiveProject is not { } project) return;
        Interlocked.Increment(ref _gen.ProjectOpen);
        Interlocked.Increment(ref _gen.AudioLoad);
        _silentTransport.Stop();
        _projectState.WaveformData = WaveformSamples.Empty;
        _projectState.TotalAudioLengthMs = 0;
        _projectState.CurrentAudioFileName = project.AudioFileName ?? "";
        await _audioLoader.LoadProjectAudioAsync(project, _projectState.CurrentProjectPath);
    }

    public async Task OpenProject()
    {
        _logger.Info(AppLogCategory.Project, "Open project/audio command invoked.");
        var startDir = !string.IsNullOrEmpty(AppConfig.LastRscpDir) ? AppConfig.LastRscpDir : AppConfig.LastProjectPath;
        // File ▸ Open was the ONE picker in the app that passed no filters at all
        // — every other one names its types — so the single dialog the user opens
        // most often was an unfiltered folder listing to hunt a project file in. The
        // first entry spans BOTH kinds because this router accepts both (audio
        // attaches to the open project, or auditions without one), so the default
        // view shows everything the command can actually take.
        var filters = new List<FilePickerFilter>
        {
            new(L("Picker_ProjectOrAudioFiles"),
                ProjectFiles.OpenablePatterns.Append("*" + DcSongFormat.Extension).Concat(AudioFileTypes.PickerPatterns).ToArray()),
            new(L("Picker_ProjectFiles"), ProjectFiles.OpenablePatterns.ToArray()),
            new(L("Picker_DcSongFiles"), new[] { "*" + DcSongFormat.Extension }),
            new(L("Picker_AudioFiles"), AudioFileTypes.PickerPatterns.ToArray()),
            FilePickerFilters.AllFiles
        };
        var filePath = await _storageService.OpenFilePickerAsync(
            L("Picker_OpenProjectOrAudio"), filters, startDir);
        if (!string.IsNullOrEmpty(filePath))
        {
            try
            {
                var dir = Path.GetDirectoryName(filePath);
                if (!string.IsNullOrEmpty(dir))
                {
                    if (AudioFileTypes.IsAudioFile(filePath)) AppConfig.LastAudioDir = dir;
                    else AppConfig.LastRscpDir = dir;
                    _config.Save();
                }
            }
            catch { /* ignore */ }
            await LoadFile(filePath);
        }
        else
        {
            _logger.Info(AppLogCategory.Project, "Open project/audio command canceled by user.");
        }
    }

    public async Task<bool> SaveProjectAsync(SaveInitiator initiator) => await Saver.SaveWithGuardAsync(false, initiator) && !IsProjectDirty;

    public Task<bool> SaveProjectAsAsync() => Saver.SaveWithGuardAsync(true, SaveInitiator.User);

    string? IProjectSaveHost.LastRscpDirectory => AppConfig.LastRscpDir;

    void IProjectSaveHost.RecordSavedPath(string projectPath, string? songName)
    {
        _config.Update(c => c.LastProjectPath = projectPath);
        _config.RecentProjects.Record(projectPath, songName);
        _autoBackup.ResetSchedule();
    }

    void IProjectSaveHost.RememberSaveAsDirectory(string directory) => _config.Update(c => c.LastRscpDir = directory);


    /// <inheritdoc />
    public async Task<bool> AttachAudioAsync(string sourcePath)
    {
        if (string.IsNullOrWhiteSpace(sourcePath) || !File.Exists(sourcePath))
        {
            _projectState.SetMessage(L("Status_AttachAudioFailed", sourcePath), StatusSeverity.Error);
            return false;
        }

        var project = _projectState.ActiveProject;
        if (project == null)
        {
            await _audioLoader.LoadAudioFile(sourcePath);
            return false;
        }

        var projectPath = _projectState.CurrentProjectPath;
        var existing = _projectState.CurrentAudioFileName;
        var newName = Path.GetFileName(sourcePath);
        if (!string.IsNullOrWhiteSpace(existing) && _messageDialog != null &&
            !await _messageDialog.ShowAsync(L("Dialog_ReplaceAudio_Title"),
                L("Dialog_ReplaceAudio_Message", Path.GetFileName(existing), newName),
                MessageDialogKind.Question, confirmation: true))
        {
            return false;
        }

        // A declined or obsolete prompt never invalidates an accepted engine load.
        if (!ReferenceEquals(project, _projectState.ActiveProject) || projectPath != _projectState.CurrentProjectPath) return false;
        var generation = Interlocked.Increment(ref _gen.AudioLoad);
        bool MayCommit() => _audioLoader.OwnsAudioLoad(project, generation) && projectPath == _projectState.CurrentProjectPath;
        var committed = false;
        try
        {
            var (reference, destination) = ProjectAudioPaths.ForAttachment(sourcePath, projectPath, _logger);
            var generateBeats = _chartEditor.Beats.Count == 0;
            var attachment = new AudioAttachment(_audioService, _audioLoader.AudioLoads, _logger, _audioLoader.ClearPlaybackAudio, L("Status_AttachAudioDecodeRefused"));
            committed = await attachment.LoadAsync(sourcePath, destination, MayCommit, _audioLoader.RestoreCurrentPlaybackAsync, waveform =>
            {
                _projectState.CommitSongAudio(project, reference);
                if (!MayCommit()) return;
                _dirtyTracker.MarkDirty();
                _audioLoader.PublishLoadedAudio(destination, waveform, generateBeats);
            });
            if (!committed) return false;
            var targetLufs = _configService.LoadAppConfig().ExportAutoVolumeTargetLufs;
            await AttachmentVolumeMeasurement.MeasureAsync(project, destination,
                () => _audioLoader.OwnsAudioLoad(project, generation) && _configService.LoadAppConfig().ExportAutoVolumeTargetLufs == targetLufs,
                _logger, targetLufs);
            if (MayCommit())
            {
                RememberAudioDirectory(sourcePath);
                _projectState.Report(CommandResult.Done("Status_AttachedAudio", Path.GetFileName(destination)));
            }
            // A caller may delete an unaccepted download on false. Once committed,
            // even an outgoing/saved project can still own that file.
            return true;
        }
        catch (Exception ex)
        {
            _logger.Error(AppLogCategory.Audio, $"Failed to attach audio '{sourcePath}'.", ex);
            if (!committed && MayCommit()) _projectState.SetMessage(L("Status_AttachAudioFailed", ex.Message), StatusSeverity.Error);
            return committed;
        }
    }


    /// <summary>Remembers the folder an attached audio file came from, so the next
    /// picker starts there. Cosmetic — never fails the attach.</summary>
    private void RememberAudioDirectory(string sourcePath)
    {
        try
        {
            var directory = Path.GetDirectoryName(Path.GetFullPath(sourcePath));
            if (string.IsNullOrEmpty(directory)) return;
            AppConfig.LastAudioDir = directory;
            _config.Save();
        }
        catch (Exception ex)
        {
            _logger.Warning(AppLogCategory.Settings,
                "Could not remember the last audio directory", ex);
        }
    }


    private void InitializeDefaultProject()
    {
        var defaultArr = new Arrangement { Name = "Lead Guitar" };
        for (var i = 0; i < 6; i++) defaultArr.TuningPitches.Add(new TuningOffset(0));
        defaultArr.Levels.Add(new ChartLevel { DifficultyIndex = 0 });

        var defaultProject = new ChartProject();
        defaultProject.Arrangements.Add(defaultArr);
        defaultProject.Chart = new ChartData { SongName = "New Song" };

        _chartEditor.ApplyProject(defaultProject, resetHistory: true);
        // Same declaration the other replace paths make: this project is not a
        // library song, so it must not inherit the identity of one. Reached from
        // startup AND from a failed startup-project reload, which can follow a
        // session that had a PSARC song open.
        _projectState.CurrentProjectPath = "";
        _projectState.CurrentSongIdentity = "";
        _projectState.CurrentAudioFileName = "";
        // An untouched default project is CLEAN, and saying so is not optional
        // here either. The tracker is baselined when this service is CONSTRUCTED,
        // but this runs later from Initialize() — so the Clear above mints a root
        // id the baseline can never match and the app is dirty from the moment it
        // launches. The title bar showed "*" on a freshly opened window and
        // closing without touching anything raised the unsaved-changes prompt.
        // (Found by smoke-running the v0.42.2 build after fixing the other five
        // replace paths — this one was exempted from the lint on exactly the
        // wrong reasoning, that construction-time baselining covered it.)
        _dirtyTracker.MarkClean();
        _logger.Info(AppLogCategory.Project,
            "Initialized default project with one Lead Guitar arrangement and one difficulty level.");
    }

    private void QueueStartupProjectReload(string startupProject, Task audioReady)
    {
        // Background priority: the reload must not compete with first paint.
        _uiDispatcher.Post(() => _ = ReloadStartupProjectAsync());

        async Task ReloadStartupProjectAsync()
        {
            try
            {
                // The existence probe Initialize() does not make on the UI thread
                // (see there): on a worker, so a parked HDD costs the reload its
                // wake-up and never the first frame.
                if (!await Task.Run(() => StartupProjectExists(startupProject)))
                {
                    InitializeDefaultProject();
                    return;
                }

                // The project load itself touches the audio service (decodes
                // the song, opens stems). Wait for the audio engine init
                // task before kicking off the load so we don't race the
                // engine_create / device-open path. The await is on a
                // worker-thread task, so the UI thread remains responsive
                // and continues pumping render/input events meanwhile.
                _logger.Info(AppLogCategory.Project,
                    $"Attempting startup project reload from '{AppConfig.LastProjectPath}'.");
                try { await audioReady; }
                catch { /* audio init errors are already logged */ }
                await _opener.LoadFile(AppConfig.LastProjectPath);
            }
            catch (Exception ex)
            {
                _logger.Error(AppLogCategory.Project,
                    $"Startup project reload failed for '{AppConfig.LastProjectPath}'.", ex);
                _projectState.SetMessage(L("Status_StartupLoadError", ex.Message), StatusSeverity.Error);
                InitializeDefaultProject();
            }
        }
    }

    private async Task InitializeAudioEngineAsync()
    {
        try
        {
            _projectState.Report(CommandResult.Done("Status_InitializingAudio"));
            _logger.Info(AppLogCategory.Audio, "Initializing audio engine.");
            // Run device probe + engine bring-up as ONE background unit.
            // Awaiting InitializeAsync directly here resumed the continuation
            // on the UI thread, which at startup is busy inflating MainWindow
            // XAML for well over a second — so ApplyAudioConfiguration (ASIO/
            // WASAPI bring-up) didn't even START until the window was done.
            // Chaining both steps on the worker shaved ~1.5 s off
            // engine-ready time, which also pulls the startup project reload
            // and the queued VST3 restores forward by the same amount.
            await Task.Run(async () =>
            {
                await _audioService.InitializeAsync().ConfigureAwait(false);
                _audioService.ApplyAudioConfiguration(AppConfig);
            }).ConfigureAwait(false);
            var bufferFrames = Math.Clamp(AppConfig.AudioBufferFrames, 16, 8192);
            var sampleRate = _audioService.ActiveSampleRate > 0 ? _audioService.ActiveSampleRate : 44100;
            var bufferMs = bufferFrames * 1000.0 / sampleRate;
            if (_audioService.ActiveSampleRate <= 0 || _audioService.ActualBufferFrames <= 0)
            {
                _logger.Warning(AppLogCategory.Audio,
                    $"Audio engine did not start. RequestedDriver={AppConfig.AudioDriver}, requestedBuffer={bufferFrames} frames (~{bufferMs:0.##}ms), actualBuffer={_audioService.ActualBufferFrames} frames.");
            }
            else
            {
                _logger.Info(AppLogCategory.Audio,
                    $"Audio engine ready. RequestedDriver={AppConfig.AudioDriver}, sampleRate={sampleRate}, requestedBuffer={bufferFrames} frames (~{bufferMs:0.##}ms), actualBuffer={_audioService.ActualBufferFrames} frames, delay={AppConfig.AudioDelayMs:0.###}ms, midiDelay={AppConfig.MidiDelayMs:0.###}ms.");
                // ConfigureAwait(false) above means we may be on a worker
                // here; status-bar bindings must be poked from the UI thread.
                _uiDispatcher.PostNormal(() =>
                    _projectState.Report(CommandResult.Done("Status_AudioEngineReady")));
            }
        }
        catch (Exception ex)
        {
            _logger.Error(AppLogCategory.Audio, "Audio engine initialization failed.", ex);
            _uiDispatcher.PostNormal(() =>
                _projectState.SetMessage(L("Status_AudioInitError", ex.Message), StatusSeverity.Error));
        }
    }

    private string L(string key) => _localization[key];

    private string L(string key, params object[] args) => _localization.Format(key, args);
}
