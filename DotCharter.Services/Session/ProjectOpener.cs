using DotCharter.Services.Import.Audio;
using DotCharter.Services.Audio.Coordination;
using DotCharter.Services.Editing;
using DotCharter.Services.Infrastructure.Recovery;
using DotCharter.Services.Infrastructure.Documents;
using DotCharter.Services.Package.DcSong;
using DotCharter.Services.Parsing.Rscp;
using DotCharter.Services.State;
using DotCharter.Localization;
using DotCharter.Tone.Diagnostics;

namespace DotCharter.Services.Session;

/// <summary>Opens a project file: the audio/<c>.dcsong</c> routing, the discard prompt, the
/// worker-thread parse, applying the chart, the audio and view restore and the final status.
/// Split out of <see cref="ProjectSessionService" />. Opening REPLACES the session, so
/// every step stays guarded by the shared open generation.</summary>
internal sealed class ProjectOpener
{
    /// <summary>Stable id so a second open replaces the pill instead of stacking
    /// one per load, exactly like the save's.</summary>
    private const string LoadTaskId = "project-load";

    private readonly IAudioPlaybackService _audioService;
    private readonly IChartEditorSurface _chartEditor;
    private readonly IConfigurationService _configService;
    private readonly ICrashRecoveryService _crashRecovery;
    private readonly IProjectDocumentService _documentService;
    private readonly IAppLogger _logger;
    private readonly ProjectState _projectState;
    private readonly IEditorTransport _transport;
    private readonly ProjectDirtyTracker _dirtyTracker;
    private readonly IStatusBarService? _statusBar;
    private readonly ILocalizationService _localization;
    private readonly DetachedCompanionBuilder _detachedCompanions;
    private readonly ProjectAutoBackup _autoBackup;
    private readonly ProjectViewMemory? _viewMemory;
    private readonly DcSongProjectOpener _dcSongOpener;
    private readonly AppConfigStore _config;
    private readonly ProjectAudioLoader _audioLoader;
    private readonly SessionGenerations _gen;
    private readonly Func<Task<bool>> _mayReplace;
    private readonly Func<string, Task<bool>> _attachAudio;
    private readonly Action _songPackageOpened;

    public ProjectOpener(IAudioPlaybackService audioService, IChartEditorSurface chartEditor, IConfigurationService configService,
        ICrashRecoveryService crashRecovery, IProjectDocumentService documentService, IAppLogger logger, ProjectState projectState,
        IFileStorageService storageService, IEditorTransport transport, ProjectDirtyTracker dirtyTracker, IStatusBarService? statusBar,
        ILocalizationService localization, DetachedCompanionBuilder detachedCompanions, ProjectAutoBackup autoBackup,
        ProjectViewMemory? viewMemory, AppConfigStore config, ProjectAudioLoader audioLoader, SessionGenerations generations,
        Func<Task<bool>> mayReplace, Func<string, Task<bool>> attachAudio, Action songPackageOpened)
    {
        _audioService = audioService;
        _chartEditor = chartEditor;
        _configService = configService;
        _crashRecovery = crashRecovery;
        _documentService = documentService;
        _logger = logger;
        _projectState = projectState;
        _transport = transport;
        _dirtyTracker = dirtyTracker;
        _statusBar = statusBar;
        _localization = localization;
        _detachedCompanions = detachedCompanions;
        _autoBackup = autoBackup;
        _viewMemory = viewMemory;
        _config = config;
        _audioLoader = audioLoader;
        _gen = generations;
        _mayReplace = mayReplace;
        _attachAudio = attachAudio;
        _songPackageOpened = songPackageOpened;
        _dcSongOpener = new DcSongProjectOpener(
            new DcSongProjectUnpacker(logger, () => configService.LoadAppConfig().FfmpegPath),
            storageService, configService, projectState, localization, logger, statusBar,
            mayReplace, path => LoadFileAsync(path, replaceConfirmed: true));
    }

    /// <summary>
    ///     Is this path a file the crash-recovery store itself wrote? Asked of the
    ///     store (through <see cref="ICrashRecoveryService.SnapshotRootDirectory" />)
    ///     rather than re-spelled here, so the two cannot drift. Null service
    ///     (tests, headless) means "no store", i.e. nothing is internal.
    /// </summary>
    internal bool IsRecoverySnapshotPath(string filePath)
    {
        var root = _crashRecovery.SnapshotRootDirectory;
        if (string.IsNullOrEmpty(root) || string.IsNullOrEmpty(filePath)) return false;
        try
        {
            var full = Path.GetFullPath(filePath);
            var rootFull = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar,
                Path.AltDirectorySeparatorChar);
            return full.StartsWith(rootFull + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            // An unrooted or malformed path is not in our store by definition.
            return false;
        }
    }

    public async Task LoadFile(string filePath)
    {
        var previous = _projectState.ActiveProject;
        var previousPath = _projectState.CurrentProjectPath;
        var preferred = await PreferProjectFileAsync(filePath);
        if (!IsCurrentProject(previous, previousPath)) return;
        await LoadFileAsync(preferred, replaceConfirmed: false);
    }

    /// <summary>
    ///     A <c>.rscp</c> with its <c>.dcproj</c> beside it is that project's Charter companion:
    ///     the <c>.dcproj</c> is the project, whichever of the two was picked, dropped or
    ///     remembered (File ▸ Open, a drop, Open Recent and the startup reload all come here).
    /// </summary>
    internal async Task<string> PreferProjectFileAsync(string filePath)
    {
        var preferred = await Task.Run(() => ProjectFiles.PreferProject(filePath));
        if (string.Equals(preferred, filePath, StringComparison.Ordinal)) return filePath;

        _logger.Info(AppLogCategory.Project, $"'{filePath}' is the Charter companion of '{preferred}'; opening the .dcproj.");
        return preferred;
    }

    /// <param name="filePath">A project, audio or <c>.dcsong</c> file.</param>
    /// <param name="replaceConfirmed">True when the caller already asked before
    /// replacing the open project (the <c>.dcsong</c> opener asks before its folder
    /// picker), so the user is not asked twice.</param>
    internal async Task LoadFileAsync(string filePath, bool replaceConfirmed)
    {
        if (await TryOpenAudioOrSongPackageAsync(filePath)) return;

        var previous = _projectState.ActiveProject;
        // Opening REPLACES the session: ApplyProject(resetHistory: true) clears
        // the undo history, so unsaved edits become unreachable the instant it
        // runs. This path is worse than the others — it also calls
        // NotifyProjectSwitched, which DELETES the previous project's crash
        // snapshot, so there is no recovery copy left either.
        if (!replaceConfirmed && !await MayReplaceOpenProjectAsync())
        {
            _logger.Info(AppLogCategory.Project,
                $"Open '{filePath}' cancelled — the user kept the unsaved project.");
            return;
        }

        if (!ReferenceEquals(previous, _projectState.ActiveProject)) return;
        // Save may migrate .rscp or give this same session its first path.
        var previousPath = _projectState.CurrentProjectPath;
        var previousAudio = _projectState.CurrentAudioFileName;
        var request = Interlocked.Increment(ref _gen.ProjectOpen);
        Interlocked.Increment(ref _gen.AudioLoad);
        var loadingProject = previous;
        var isInternalSnapshot = IsRecoverySnapshotPath(filePath);
        // The arrangements ApplyProject and the view memory pick are the open's, not user switches.
        using var opening = _projectState.BeginProjectOpen();

        try
        {
            _logger.Info(AppLogCategory.Project, $"Loading project file '{filePath}'.");
            // A LOAD is the one heavy project operation that had no pill. The
            // deserialize, the spacing enforce and the audio decode below take
            // whole seconds on a dense chart, and for all of them the status rail
            // kept showing the PREVIOUS project's message — a silent wait that
            // reads as a dead click. Begun here, completed in the finally, so it
            // covers every exit path exactly as the save's does.
            _statusBar?.BeginTask(LoadTaskId, L("Status_LoadingProject"));
            // Parsing + spacing enforcement are CPU/IO-bound and touch only
            // the freshly loaded (not yet applied) project, so run them on a
            // worker thread — otherwise opening a dense multi-arrangement
            // chart freezes the window for the whole deserialize.
            var layoutChanged = false;
            var project = await Task.Run(() =>
            {
                var loaded = _documentService.LoadChart(filePath);
                if (!isInternalSnapshot && (ProjectFiles.IsProject(filePath) ||
                                           CharterRscp.IsCharterProject(filePath) && CharterRscp.IsWrittenByDotCharter(filePath)))
                {
                    layoutChanged = ProjectFolderTidy.Run(filePath, loaded, _logger);
                }
                ChartSpacingEnforcer.EnforceProject(loaded, _configService.LoadAppConfig());
                return loaded;
            });
            if (request != Volatile.Read(ref _gen.ProjectOpen) ||
                !IsCurrentOpenSource(previous, previousPath, previousAudio))
            {
                return;
            }
            loadingProject = project;
            _logger.Info(AppLogCategory.Project,
                $"Project spacing enforced after load. Arrangements={project.Arrangements.Count}, beats={project.Beats.Count}, bpm={project.Bpm:0.###}.");
            _projectState.CurrentProjectPath = filePath;
            // Project files carry no library identity. Clear the outgoing song's
            // cache identity before resolving this project's media and waveform.
            _projectState.CurrentSongIdentity = "";
            // A crash-recovery snapshot is an INTERNAL artifact this app wrote,
            // not a project the user has on disk — so it may not become the
            // "last project" or an Open Recent row. This avoids two failures:
            // RecoveryViewModel repointed LastProjectPath afterwards but
            // ONLY on the success path, so a recovery that failed to load left
            // the next launch's startup reload opening
            // ConfigRoot/recovery/<hash>.rscp as the project — and nothing at all
            // repointed the MRU, so the recovery copy sat in File ▸ Open Recent
            // wearing the song's real name, one click from a Ctrl+S into the
            // recovery folder.
            if (!isInternalSnapshot) _config.Update(c => c.LastProjectPath = filePath);
            _autoBackup.ResetSchedule();

            _chartEditor.ApplyProject(project, resetHistory: true);
            _transport.Bpm = project.Bpm;

            // UNCONDITIONAL, exactly like every other replace path (the song
            // browser, New Project, the EOF importer, crash recovery).
            // This assignment must not sit INSIDE the `has audio` branch: an
            // audio-less project (an RS1 chart-only import) would inherit the
            // PREVIOUS song's reference: AssembleProject writes
            // ProjectState.CurrentAudioFileName into project.AudioFileName
            // unconditionally, and it is the entry point for the manual save, the
            // auto-backup, the crash snapshot, checkpoint create, the Rocksmith
            // export and the diagnostics bundle — so the first save would stamp the
            // previous song's <musicFileName> into this project. AttachAudioAsync
            // read the same stale value and asked "replace the song audio?" for a
            // project that had none.
            _projectState.CurrentAudioFileName = project.AudioFileName ?? "";

            // The applied chart is the disk baseline even if audio fails. Declare it
            // before yielding: edits during audio loading must remain unsaved, and
            // CleanMarked retires only the outgoing session's recovery snapshot here.
            _dirtyTracker.MarkClean();

            var missingAudioName = await LoadAudioAndRestoreViewAsync(project, filePath, isInternalSnapshot);
            if (!IsCurrentProject(project, filePath)) return;

            FinishOpenedProject(project, filePath, isInternalSnapshot, missingAudioName);
            if (layoutChanged) _detachedCompanions.Schedule(filePath, ChartProjectCloner.Clone(project, retainIdentities: true), _projectState.TotalAudioLengthMs);
        }
        catch (Exception ex)
        {
            _logger.Error(AppLogCategory.Project, $"Error loading project '{filePath}'.", ex);
            if (request == Volatile.Read(ref _gen.ProjectOpen) && ReferenceEquals(loadingProject, _projectState.ActiveProject))
                _projectState.SetMessage(L("Status_LoadProjectError", ex.Message), StatusSeverity.Error);
        }
        finally
        {
            // The pill must go on EVERY exit path — a load that threw would
            // otherwise leave "Opening project…" on the rail forever.
            if (request == Volatile.Read(ref _gen.ProjectOpen)) _statusBar?.CompleteTask(LoadTaskId);

        }
    }

    /// <summary>Audio and <c>.dcsong</c> files take their own paths; true when handled.</summary>
    internal async Task<bool> TryOpenAudioOrSongPackageAsync(string filePath)
    {
        // Audio goes to the audio path, ALWAYS. Testing only .wav/.ogg
        // would let a dropped .mp3/.flac fall through to the project loader below, where
        // ResolveFormat throws NotSupportedException and the blanket catch reports
        // it as "error loading project" — a corrupt-project message for a perfectly
        // good song. The engine decodes every format in AudioFileTypes.
        if (AudioFileTypes.IsAudioFile(filePath))
        {
            // With a project open, dropping audio ATTACHES it (copied into the
            // project folder, reference written, so it survives save/reopen).
            // Without one there is nothing to attach to, so keep the historical
            // audition behaviour.
            if (_projectState.ActiveProject != null)
            {
                _logger.Info(AppLogCategory.Audio,
                    $"Attaching dropped/opened audio file '{filePath}' to the open project.");
                await _attachAudio(filePath);
                return true;
            }

            _logger.Info(AppLogCategory.Audio, $"Loading dropped/opened audio file '{filePath}'.");
            await _audioLoader.LoadAudioFile(filePath);
            return true;
        }

        // A song package opens as a NEW project folder it unpacks first.
        if (string.Equals(Path.GetExtension(filePath), DcSongFormat.Extension, StringComparison.OrdinalIgnoreCase))
        {
            var before = _projectState.ActiveProject;
            await _dcSongOpener.OpenAsync(filePath);
            if (!ReferenceEquals(before, _projectState.ActiveProject)) _songPackageOpened();
            return true;
        }

        return false;
    }

    internal bool IsCurrentProject(ChartProject? project, string path) =>
        ReferenceEquals(project, _projectState.ActiveProject) && path == _projectState.CurrentProjectPath;

    internal bool IsCurrentOpenSource(ChartProject? project, string path, string audio) =>
        IsCurrentProject(project, path) && audio == _projectState.CurrentAudioFileName;

    internal void FinishOpenedProject(ChartProject project, string filePath, bool isInternalSnapshot, string missingAudioName)
    {
        _logger.Info(AppLogCategory.Project,
            $"Loaded project '{filePath}'. Song='{project.Chart.SongName}', arrangements={project.Arrangements.Count}, beats={project.Beats.Count}, audio='{project.AudioFileName}'.");
        // A project whose declared audio is gone loaded to a SILENT transport
        // and said "Loaded Chart" — so pressing play produced silence with no
        // explanation anywhere the user looks (the only record was a log
        // line). Say which file is missing and name the menu route that fixes
        // it; File ▸ Attach audio… is the command that exists for exactly
        // this, and it re-points the project's reference.
        if (!string.IsNullOrEmpty(project.NewerWriterVersion))
        {
            _projectState.SetMessage(L("Status_ProjectFromNewerBuild", project.NewerWriterVersion), StatusSeverity.Warning);
        }
        else
        {
            _projectState.SetMessage(
                missingAudioName.Length > 0
                    ? L("Status_ProjectAudioMissingOnOpen", missingAudioName)
                    : L("Status_LoadedChart", ProjectDisplayName.For(filePath, project.Chart)),
                missingAudioName.Length > 0 ? StatusSeverity.Warning : StatusSeverity.Info);
        }
        // After the swap succeeded — a file that failed to parse or a
        // declined discard prompt must not enter the MRU. Nor may a crash
        // snapshot: see the note beside LastProjectPath above.
        if (!isInternalSnapshot) _config.RecentProjects.Record(filePath, project.Chart?.SongName);
    }

    /// <summary>
    ///     Loads the audio, then puts back what the owner had on screen in this project:
    ///     the active arrangement, the ghost and stacked selections and the playhead.
    ///     A crash snapshot is no project of its own and restores nothing.
    /// </summary>
    internal async Task<string> LoadAudioAndRestoreViewAsync(ChartProject project, string filePath, bool isInternalSnapshot)
    {
        var missingAudioName = await _audioLoader.LoadProjectAudioAsync(project, filePath);
        if (!IsCurrentProject(project, filePath)) return missingAudioName;
        if (!isInternalSnapshot && _viewMemory?.Restore(project, filePath) is { } savedPlayheadMs)
        {
            var playheadMs = Math.Clamp(savedPlayheadMs, 0, Math.Max(0, _projectState.TotalAudioLengthMs));
            _projectState.CurrentTimeMs = playheadMs;
            _audioService.SeekTo(playheadMs);
        }

        return missingAudioName;
    }

    private Task<bool> MayReplaceOpenProjectAsync() => _mayReplace();

    private string L(string key) => _localization[key];

    private string L(string key, params object[] args) => _localization.Format(key, args);
}
