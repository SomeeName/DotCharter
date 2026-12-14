// RsTonePlaybackCoordinator: the song's tone preparation, the run, the editor-preview and song-tone-edit drivers, and the levelling; RsTone* collaborators do the rest.
using System.ComponentModel;
using System.Threading.Channels;
using DotCharter.Tone.Audio.Dsp;
using DotCharter.Tone.Audio.Dsp.RsToneConversion;
using DotCharter.Services.Library;
using DotCharter.Tone.Parsing.Psarc;
using static DotCharter.Services.Audio.Coordination.RsToneArrangementTones;
using ProjectState = DotCharter.Services.State.ProjectState;

namespace DotCharter.Services.Audio.Coordination;

/// <summary>Which tone is live and whether it was reproduced 1:1, for an optional
/// HUD badge. Raised on the apply thread — subscribers marshal to the UI.</summary>
/// <param name="ToneName">The tone as the chart (or the edit) named it.</param>
/// <param name="WasApproximated">The conversion approximated or skipped gear.</param>
/// <param name="SongIdentity">The prepared SONG the tone belongs to, or null when the
/// tone is the open project's own (the editor preview, an own chart) — the key a
/// song tone's saved data (edits, the chart synth's instrument override) uses.</param>
/// <param name="PackageToneKey">The package's own key for the tone (what that data is
/// saved under), or null when it is not a package tone.</param>
public sealed record ActiveToneInfo(
    string ToneName, bool WasApproximated, string? SongIdentity = null, string? PackageToneKey = null);

/// <summary>
///     Who currently owns the DSP tone rig. There is exactly ONE owner at a time
///     and exactly one snapshot of the player's manual chain, which is the whole
///     reason the editor's tone preview lives in this coordinator instead of a
///     second one: two owners would each snapshot "the manual chain" and the
///     second would save the FIRST one's tone rig as if the player had built it.
/// </summary>
public enum RsToneDriver
{
    /// <summary>Nothing is driving; the chain is the player's own board.</summary>
    None,

    /// <summary>A Play Mode run (<see cref="RsTonePlaybackCoordinator.BeginRun" />).</summary>
    PlayModeRun,

    /// <summary>The chart editor's tone preview
    /// (<see cref="RsTonePlaybackCoordinator.BeginPreview" />).</summary>
    EditorPreview,

    /// <summary>The player editing ONE of a song's tones in the rig before the run
    /// (<see cref="RsTonePlaybackCoordinator.BeginToneEdit" />).</summary>
    SongToneEdit
}

/// <summary>
/// Drives the in-house tone-rig from a song's Rocksmith in-game tones during a
/// Play Mode run (Phase 2 of the "Use in-game tones" feature). Sibling of
/// <see cref="AudioPlaybackCoordinator"/>.
///
/// <para><b>How it hooks into playback.</b> <see cref="PrepareForSong"/> (called
/// on the pre-play TuningCheck screen) reads the song's tone JSON once, converts
/// every tone the arrangement references to a cached <see cref="DcRigPreset"/> +
/// <see cref="ConversionReport"/>, and returns a badge summary — it applies
/// NOTHING. <see cref="BeginRun"/> (called from <c>PlayModeViewModel.BeginGameplay</c>
/// when the toggle is on) snapshots the player's manual chain, applies the tone
/// active at the current playhead (pre-roll, so the rig is armed before the first
/// note), then subscribes to <c>ProjectState.CurrentTimeMs</c> — the SAME
/// coalesced ≤60 Hz UI-thread playhead <see cref="AudioPlaybackCoordinator"/>
/// already publishes, so there is NO second 250 Hz timer. On each tick the pure
/// <see cref="RsToneScanner"/> reports whether the active tone changed (cheap,
/// allocation-free on the no-change path); a change is handed to a single-consumer
/// latest-wins worker that runs <see cref="DcRigApplier"/> OFF the UI thread.
/// <see cref="EndRun"/> stops the worker and restores the manual chain. The
/// player's VST chain is never touched (only the dcrig nodes).</para>
///
/// <para><b>The chart editor's tone preview (0.56) is the SAME machinery with a
/// different tone SOURCE.</b> <see cref="PrepareForProject"/> converts the open
/// project's own authored <see cref="ChartProject.ToneDefinitions"/> instead of a
/// package's tone JSON, and <see cref="BeginPreview"/>/<see cref="EndPreview"/>
/// drive and restore through the identical snapshot/worker/scanner path. It is
/// deliberately NOT a second coordinator: there is one manual-chain snapshot and
/// one run generation (<see cref="RsToneBoardKeeper"/>), so a Play Mode run taking over from a live
/// preview (and the still-pending restore of either) is handled by machinery that
/// already exists. <see cref="Driver"/> names the single owner.</para>
///
/// Never throws; a tone with no converted preset keeps the current rig (logged).
/// </summary>
public sealed class RsTonePlaybackCoordinator
{
    private readonly IDspChainService _chain;
    private readonly DcRigApplier _applier;
    private readonly ProjectState _projectState;
    private readonly IConfigurationService _config;
    private readonly RsToneSongPreference _songPreference;
    private readonly IAppLogger? _logger;
    private readonly IGameplayToneHud? _toneHud;
    private readonly PropertyChangedEventHandler _onProjectStateChanged;
    private readonly RsToneDefinitionConverter _toneConverter;
    private readonly RsToneSongEditOverlay _songEdits;
    private readonly RsToneBoardKeeper _board;
    private readonly RsToneApplyQueue _applyQueue;

    // Test seam: how tone definitions are read for a package path. Defaults to the
    // plugin's importer (PackageTones; none in a build without one: no package tones);
    // a unit test overrides it to inject tone JSON without a package.
    internal Func<string, IReadOnlyList<PsarcToneDefinition>> ToneDefinitionSource =
        DotCharter.Services.Plugins.PackageTones.Read;

    // Test seam: how a song's EDITED tones are read, by song identity.
    internal Func<string, IReadOnlyDictionary<string, DcRigPreset>> SongTonesSource =
        identity => Services.Audio.Dsp.Tones.SongToneEditStore.Default.Read(identity);

    // The package's conversions WITH the prepared song's edits laid over them
    // (OverlaySongEdits, ToneEdit partial). The bare conversions are cached per
    // package path beside them, because one package can hold hundreds of songs.
    private Dictionary<string, DcRigPreset> _presets = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, ConversionReport> _reports = new(StringComparer.OrdinalIgnoreCase);
    private string? _convertedPsarcPath;

    /// <summary>The arrangement the last <see cref="PrepareForSong"/> was handed,
    /// held WEAKLY and read back through <see cref="PreparedArrangement"/>.
    /// <para>Identity without ownership: this coordinator is an app-wide
    /// singleton, so a strong field here pinned the whole chart graph — levels,
    /// notes, chords, hand shapes, anchors — of every arrangement the session ever
    /// prepared, for the life of the process. What is handed in is always
    /// <see cref="ProjectState.ActiveArrangement"/>, so the target stays
    /// resolvable for exactly as long as the arrangement is the loaded one, and
    /// the closed project becomes collectable the moment it is switched away.</para>
    /// <para>Clearing it at a lifecycle point is NOT the fix: <see cref="EndRun"/>
    /// is reachable from the <c>UseInGameTones</c> toggle
    /// (<c>PlaySongTonesViewModel</c>), which turns the tones off and on again
    /// mid-run and needs <see cref="BeginRun"/> to still find the prepare.</para>
    /// </summary>
    private WeakReference<Arrangement>? _preparedArrangement;

    private string? _preparedSongIdentity;

    // ---- editor tone preview (its own tone SOURCE, the same rig) ----
    // Kept apart from the psarc cache above rather than sharing it: a
    // PrepareForSong while a preview drives would otherwise swap the maps under
    // the live scanner and every apply would silently no-op ("no converted
    // preset"), which is exactly the class of failure this file is full of.
    private Dictionary<string, DcRigPreset> _previewPresets = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, ConversionReport> _previewReports = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The editor preview's own arrangement — same weak-identity rule as
    /// <see cref="_preparedArrangement"/>, for the same reason.</summary>
    private WeakReference<Arrangement>? _previewArrangement;

    /// <summary>The prepared arrangement, or null once it has been collected —
    /// which can only happen after the project that owned it was closed.</summary>
    private Arrangement? PreparedArrangement => Resolve(_preparedArrangement);

    /// <summary>The preview's arrangement, or null once it has been collected.</summary>
    private Arrangement? PreviewArrangement => Resolve(_previewArrangement);

    private static WeakReference<Arrangement>? WeakRef(Arrangement? arrangement) =>
        arrangement is null ? null : new WeakReference<Arrangement>(arrangement);

    private static Arrangement? Resolve(WeakReference<Arrangement>? weak) =>
        weak is not null && weak.TryGetTarget(out var arrangement) ? arrangement : null;

    /// <summary>True when the last prepare converted the OPEN PROJECT's own
    /// authored tone bodies rather than a package's — an own chart played from
    /// Play Mode. <see cref="BeginRun"/> reads it to point at the right maps;
    /// written with <see cref="LastSummary"/> by <see cref="PublishSummary"/>.</summary>
    private volatile bool _preparedFromProject;

    /// <summary>Bumped by every prepare: only the newest publishes.</summary>
    private long _prepareGeneration;
    private readonly object _prepareGate = new();

    /// <summary>The maps the CURRENTLY driving source applies from — the psarc
    /// cache for a run, the project's own tones for the editor preview. Assigned
    /// before <see cref="StartDriving"/> and read by the apply worker.</summary>
    private volatile Dictionary<string, DcRigPreset> _activePresets =
        new(StringComparer.OrdinalIgnoreCase);

    private volatile Dictionary<string, ConversionReport> _activeReports =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>True while <see cref="_activePresets"/> is the open PROJECT's tones (the
    /// preview maps), false for a package's. Set with every assignment of the maps
    /// and stable for the life of a driver — unlike the maps' identity, which the
    /// levelling republishes mid-run, so an apply can never ask "is this the
    /// preview's map?" by reference and catch the old one.</summary>
    private volatile bool _activeIsProjectSource;

    private RsToneDriver _driver = RsToneDriver.None;
    private readonly object _convertGate = new();
    // The in-flight background conversion started by PrepareForSongAsync. BeginRun
    // skips if a run begins before it finishes, never blocking the UI thread on it.
    private volatile Task? _prepareInFlight;

    private RsToneScanner? _scanner;

    /// <summary>Test seam: completes when the background restore started by the
    /// last <see cref="EndRun"/> has finished (or immediately if none is in
    /// flight). Production code never needs to await it.</summary>
    internal Task RestoreCompletion => _board.RestoreCompletion;

    public RsTonePlaybackCoordinator(
        IDspChainService chain,
        DcRigApplier applier,
        ProjectState projectState,
        IConfigurationService config,
        DotCharter.Tone.Audio.Dsp.Presets.IDspTonePresetService? tonePresets = null,
        IAppLogger? logger = null,
        IGameplayToneHud? toneHud = null,
        IToneLoudnessMeter? loudnessMeter = null)
    {
        _toneHud = toneHud;
        _levelling = new RsToneLevelling(loudnessMeter);
        _chain = chain;
        _applier = applier;
        _projectState = projectState;
        _config = config;
        _songPreference = new RsToneSongPreference(config, tonePresets, logger);
        _logger = logger;
        _onProjectStateChanged = OnProjectStatePropertyChanged;
        _toneConverter = new RsToneDefinitionConverter(logger);
        _songEdits = new RsToneSongEditOverlay(logger);
        _board = new RsToneBoardKeeper(chain, applier);
        _applyQueue = new RsToneApplyQueue(logger);
    }

    /// <summary>The tone timeline the rig is driven from right now (null while nothing drives).
    /// Read by the Rocksmith preview to send the next tone ahead of its change.</summary>
    public RsToneSchedule? ActiveSchedule => _scanner?.Schedule;

    /// <summary>The project state whose playhead drives the tones.</summary>
    internal ProjectState ProjectState => _projectState;

    /// <summary>The summary from the last <see cref="PrepareForSong"/>.</summary>
    public RsToneConversionSummary LastSummary { get; private set; } = RsToneConversionSummary.None;

    /// <summary>The summary from the last <see cref="PrepareForProject"/> — the
    /// editor tone preview's availability answer.</summary>
    public RsToneConversionSummary LastPreviewSummary { get; private set; } = RsToneConversionSummary.None;

    /// <summary>True between <see cref="BeginRun"/>/<see cref="BeginPreview"/> and
    /// the matching stop. <see cref="Driver"/> says WHICH of the two.</summary>
    public bool IsDriving { get; private set; }

    /// <summary>Who owns the rig right now. There is only ever one.</summary>
    public RsToneDriver Driver => _driver;

    /// <summary>True while the chart editor's tone preview is driving.</summary>
    public bool IsPreviewing => _driver == RsToneDriver.EditorPreview;

    /// <summary>
    ///     True from the moment a song's tone takes the rig until the player's own
    ///     board is restored onto it — through the background restore after a stop,
    ///     and for good after <see cref="AbandonPreview" /> (shutdown), which restores
    ///     nothing. The player's tone session persists nothing while this is true
    ///     (<c>ToneSessionService.BoardDisplaced</c>), so a song tone is never saved
    /// as the player's rig.
    /// </summary>
    public bool IsPlayersBoardDisplaced => _board.IsBoardDisplaced;

    /// <summary>True while the off-UI-thread tone conversion started by
    /// <see cref="PrepareForSongAsync"/> is still running. <see cref="BeginRun"/>
    /// skips (does not drive) in that window — the VM surfaces it as a small
    /// 'Tones loading…' badge instead of a silent no-op (plan 2.5).</summary>
    public bool IsPrepareInFlight => _prepareInFlight is { IsCompleted: false };

    /// <summary>The tone the rig is currently rebuilt as (for a HUD badge).</summary>
    public string CurrentToneName => _board.ActiveToneKey;

    /// <summary>Raised on each successful tone apply (including the initial
    /// take-over) — optional live HUD badge. Fired on the apply thread.</summary>
    public event Action<ActiveToneInfo>? ActiveToneChanged;

    /// <summary>
    ///     Raised when nothing is driving the rig any more (either driver), so a
    ///     live tone read-out can CLEAR rather than freeze on the last tone it saw.
    ///     <para>
    ///         A separate event from <see cref="ActiveToneChanged" /> on purpose:
    ///         an apply of "" is not a thing, and a stop is not an apply. Fired on
    ///         the UI thread (every stop path is), but subscribers must not assume
    ///         it — <see cref="StopDriving" /> is reachable from teardown.
    ///     </para>
    /// </summary>
    public event Action? DrivingStopped;

    // -------------------------------------------------------------- pre-play

    /// <summary>Dry-convert (applies nothing) the tones of the song/arrangement
    /// about to be played and return a summary for the pre-play badge.
    /// <para><paramref name="psarcPath"/> picks the tone SOURCE, and BOTH are
    /// real: a path converts from the PACKAGE, null/empty converts the open
    /// project's own <see cref="ChartProject.ToneDefinitions"/> (see
    /// <see cref="BuildSummary"/>). It does NOT mean "no tones".
    /// An edited CDLC saved as a <c>.dcproj</c> takes the second
    /// branch: its bodies came from the package, but the package is gone.</para>
    /// <paramref name="songIdentity"/> is the practice-profile song key
    /// (<c>"lib:&lt;SongKey&gt;"</c> / project path) that keys the lookup of the
    /// per-song <see cref="SongTonePreference"/> at <see cref="BeginRun"/>.
    /// A <c>.dcsong</c> path counts as null: its tone bodies are its chart's, which
    /// the open project already holds (<see cref="PackageToneSource"/>).
    /// Never throws.</summary>
    public RsToneConversionSummary PrepareForSong(string? psarcPath, Arrangement? arrangement, string? songIdentity = null)
    {
        psarcPath = PackageToneSource(psarcPath);
        var pending = new TaskCompletionSource<RsToneConversionSummary>(TaskCreationOptions.RunContinuationsAsynchronously);
        var generation = BeginPrepare(arrangement, songIdentity, pending.Task);
        PrepareBegunForTesting?.Invoke();
        var summary = RsToneConversionSummary.None;
        try
        {
            lock (_convertGate)
            {
                if (Volatile.Read(ref _prepareGeneration) != generation) return summary;
                return summary = PublishSummary(BuildSummary(psarcPath, arrangement, songIdentity), psarcPath, generation);
            }
        }
        finally
        {
            pending.TrySetResult(summary);
        }
    }

    /// <summary>Runs right after a prepare has begun, before its summary is built; for tests.</summary>
    internal Action? PrepareBegunForTesting { get; set; }

    /// <summary>Records the song about to be prepared and, in the SAME critical section, the task that
    /// publishes its summary: a <see cref="BeginRun" /> on another thread sees either the previous song
    /// whole or the new one still in flight, never the new arrangement beside the previous summary.</summary>
    private long BeginPrepare(Arrangement? arrangement, string? songIdentity, Task inFlight)
    {
        lock (_prepareGate)
        {
            _preparedArrangement = WeakRef(arrangement);
            _preparedSongIdentity = songIdentity;
            _prepareInFlight = inFlight;
            return ++_prepareGeneration;
        }
    }

    /// <summary>Publishes a summary with its source unless a newer prepare started.</summary>
    private RsToneConversionSummary PublishSummary(RsToneConversionSummary summary, string? psarcPath, long generation)
    {
        lock (_prepareGate)
        {
            if (Volatile.Read(ref _prepareGeneration) != generation) return summary;
            _preparedFromProject = string.IsNullOrWhiteSpace(psarcPath) && summary.HasTones;
            LastSummary = summary;
            return summary;
        }
    }

    /// <summary>Off-UI-thread variant of <see cref="PrepareForSong"/>: the expensive part — reading + parsing + converting EVERY tone in
    /// the package — runs on a background thread so the pre-play screen never
    /// stalls the UI. The prepared arrangement is recorded synchronously (so
    /// <see cref="BeginRun"/> sees the right one immediately); the badge
    /// <see cref="LastSummary"/> updates when the conversion finishes. Only a song
    /// with NO tone bodies to convert at all short-circuits inline (no thread
    /// hop) — an own chart with authored tones has real conversion work and takes
    /// the same background path a package does. Overlapping prepares publish only the
    /// newest one's summary; an older one still queued converts nothing. Never throws.</summary>
    public Task<RsToneConversionSummary> PrepareForSongAsync(string? psarcPath, Arrangement? arrangement, string? songIdentity = null)
    {
        psarcPath = PackageToneSource(psarcPath);
        var pending = new TaskCompletionSource<RsToneConversionSummary>(TaskCreationOptions.RunContinuationsAsynchronously);
        var generation = BeginPrepare(arrangement, songIdentity, pending.Task);
        PrepareBegunForTesting?.Invoke();

        // Nothing to convert from either source — compute inline, no thread hop.
        if (arrangement is null ||
            (string.IsNullOrWhiteSpace(psarcPath) &&
             (_projectState.ActiveProject?.ToneDefinitions.Count ?? 0) == 0))
        {
            Complete(pending, () => PublishSummary(BuildSummary(psarcPath, arrangement, songIdentity), psarcPath, generation));
            return pending.Task;
        }

        // One build at a time, so a newer prepare's conversion lands last; publish BEFORE
        // the task completes, so a BeginRun seeing it complete sees its LastSummary.
        _ = Task.Run(() => Complete(pending, () =>
        {
            lock (_convertGate)
            {
                if (Volatile.Read(ref _prepareGeneration) != generation) return RsToneConversionSummary.None;
                return PublishSummary(BuildSummary(psarcPath, arrangement, songIdentity), psarcPath, generation);
            }
        }));
        return pending.Task;
    }

    /// <summary>Completes the prepare's task with <paramref name="build" />'s summary, or its fault.</summary>
    private static void Complete(TaskCompletionSource<RsToneConversionSummary> pending, Func<RsToneConversionSummary> build)
    {
        try
        {
            pending.TrySetResult(build());
        }
        catch (Exception ex)
        {
            pending.TrySetException(ex);
        }
    }

    /// <summary>The archive to read tone bodies from: a Rocksmith <c>.psarc</c>, or null
    /// for anything else — a <c>.dcsong</c> carries its tones in its chart, which is the
    /// open project's own, so it takes the own-chart branch.</summary>
    internal static string? PackageToneSource(string? path) =>
        LibraryArchiveFiles.KindOf(path) == LibrarySourceKind.Psarc ? path : null;

    private RsToneConversionSummary BuildSummary(string? psarcPath, Arrangement? arrangement, string? songIdentity)
    {
        var dspAvailable = _chain is not NullDspChainService;

        if (arrangement is null)
            return new RsToneConversionSummary(false, dspAvailable, 0, 0, 0, Array.Empty<string>());

        if (string.IsNullOrWhiteSpace(psarcPath))
        {
            // An OWN chart. Its tone bodies are the project's own authored ones —
            // the same source the chart editor's preview drives from. Play Mode
            // must not read packages only, or a chart authored HERE,
            // with tones dialled in the Tone Designer and tone changes placed on
            // its timeline, would play completely dry: the one song whose tones the
            // player definitely meant.
            var project = _projectState.ActiveProject;
            if (project is null || project.ToneDefinitions.Count == 0)
                return new RsToneConversionSummary(false, dspAvailable, 0, 0, 0, Array.Empty<string>());

            return BuildPreviewSummary(project, arrangement, bodyEdits: null);
        }

        EnsureConverted(psarcPath!);
        LevelPackageTones(arrangement, songIdentity);

        return _songEdits.WithSongEdits(
            RsToneSummaryBuilder.Build(System.IO.Path.GetFileName(psarcPath), arrangement, _presets, _reports, dspAvailable, _logger),
            songIdentity);
    }

    /// <summary>Read + parse + convert every tone in the package once, cached by
    /// psarc path so an arrangement switch on the same song doesn't re-read.</summary>
    private void EnsureConverted(string psarcPath)
    {
        // Serialize conversions: PrepareForSongAsync may run this on a background
        // thread while another prepare (or a re-entrant summary) is in flight. The
        // maps are built into LOCALS and published by a single atomic reference
        // assignment at the end, so an unsynchronized reader (BuildSummary /
        // ApplyToneKey) always sees a fully-built dictionary, never a half-populated one.
        lock (_convertGate)
        {
            if (string.Equals(_convertedPsarcPath, psarcPath, StringComparison.Ordinal)) return;

            var presets = new Dictionary<string, DcRigPreset>(StringComparer.OrdinalIgnoreCase);
            var reports = new Dictionary<string, ConversionReport>(StringComparer.OrdinalIgnoreCase);
            var volumes = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);

            IReadOnlyList<PsarcToneDefinition> defs;
            try
            {
                defs = ToneDefinitionSource(psarcPath);
            }
            catch (Exception ex)
            {
                _logger?.Warning(AppLogCategory.Audio, $"RsTone: reading tones from '{psarcPath}' failed.", ex);
                // Publish the (empty) maps + mark converted so we don't re-read every tick.
                _songEdits.SetBase(presets, reports, []);
                _packageConverted = presets;
                _packageVolumes = volumes;
                _convertedPsarcPath = psarcPath;
                return;
            }

            _toneConverter.ConvertInto(defs, presets, reports, volumes);

            _songEdits.SetBase(presets, reports, defs);
            _packageConverted = presets;
            _packageVolumes = volumes;
            _convertedPsarcPath = psarcPath;

            _logger?.Info(AppLogCategory.Audio,
                $"RsTone: converted {defs.Count} tone(s) from '{System.IO.Path.GetFileName(psarcPath)}' " +
                $"→ {presets.Count} preset key(s).");
        }
    }

    // ------------------------------------------------------------------ run

    /// <summary>Take over the DSP chain for a run. No-op (returns false) when the
    /// toggle is off, the DSP is unavailable, or the arrangement exposes no tones.
    /// Consults the per-song <see cref="SongTonePreference"/> first: 'My tone'
    /// applies the chosen user preset once and never drives; 'In-game tones'
    /// forces driving even when the global toggle is off.</summary>
    public bool BeginRun()
    {
        if (_driver == RsToneDriver.PlayModeRun) return true;

        // A run OWNS the rig. Without this the editor's tone preview — which is
        // driving the SAME chain through the same scanner — would satisfy the old
        // `if (IsDriving) return true` and the run would silently play the whole
        // song on the preview's schedule, having never built its own.
        // The same for a song-tone edit: the edit was of THIS song's tone, and the
        // run restores-then-drives from the one snapshot of the player's board.
        if (_driver is RsToneDriver.EditorPreview or RsToneDriver.SongToneEdit)
        {
            _logger?.Info(AppLogCategory.Audio,
                $"RsTone: a Play Mode run is taking the rig over from {_driver}.");
            StopDriving();
        }

        var pref = _songPreference.Resolve(_preparedSongIdentity);
        if (pref?.Mode == SongTonePreference.MyToneMode)
        {
            // Per-song "My tone": the player's saved profile IS the tone for
            // this song — apply it once (same as picking it in the pedalboard
            // browser) and do NOT drive switches or touch the snapshot.
            _songPreference.ApplyMyTone(pref.PresetId);
            return false;
        }

        var forceInGame = pref?.Mode == SongTonePreference.InGameMode;

        var arr = PreparedArrangement;
        if (arr is null)
        {
            _logger?.Info(AppLogCategory.Audio, "RsTone: BeginRun skipped — no prepared arrangement.");
            return false;
        }
        if (_prepareInFlight is { IsCompleted: false })
        {
            // Prepare (the off-UI-thread conversion) hasn't finished — skip this
            // run gracefully rather than block the UI thread waiting for it.
            _logger?.Info(AppLogCategory.Audio, "RsTone: BeginRun skipped — tone conversion still in progress.");
            return false;
        }
        if (_chain is NullDspChainService)
        {
            _logger?.Info(AppLogCategory.Audio,
                "RsTone: BeginRun skipped — no native DSP rig (NullDspChainService). " +
                "The native DLL was built without the dca_engine_dsp_* ABI; rebuild it to enable in-game tones.");
            return false;
        }
        if (!LastSummary.HasTones)
        {
            _logger?.Info(AppLogCategory.Audio,
                "RsTone: BeginRun skipped — the prepared arrangement exposes no convertible tones.");
            return false;
        }
        if (!forceInGame && !_config.LoadAppConfig().UseInGameTones)
        {
            _logger?.Info(AppLogCategory.Audio, "RsTone: BeginRun skipped — 'Use in-game tones' is off in config.");
            return false;
        }

        // Whichever source the prepare actually converted from — the package cache
        // for a library song, the project's own authored bodies for an own chart.
        _activePresets = _preparedFromProject ? _previewPresets : _presets;
        _activeIsProjectSource = _preparedFromProject;
        _activeReports = _preparedFromProject ? _previewReports : _reports;
        StartDriving(BuildSchedule(arr, _projectState.Beats), RsToneDriver.PlayModeRun);
        return true;
    }

    /// <summary>Take the rig over: snapshot the manual chain, start the apply
    /// worker, apply the tone at the playhead and subscribe to it. Shared by
    /// <see cref="BeginRun"/> and <see cref="BeginPreview"/> — the two differ only
    /// in their gating and their tone SOURCE, never in how the chain is driven.
    /// <see cref="_activePresets"/>/<see cref="_activeReports"/> must already point
    /// at that source.</summary>
    private void StartDriving(RsToneSchedule schedule, RsToneDriver driver)
    {
        _scanner = new RsToneScanner(schedule);

        // From here on the chain is the song's, not the player's: snapshot the
        // player's board (or adopt a still-pending restore's) and replay the driving
        // tone on every engine rebuild until the stop.
        _board.TakeOver();

        // Start the off-UI-thread apply worker (latest-wins, coalesces rapid
        // ToneChange clusters into one apply).
        _applyQueue.Start(ApplyToneKey, GlideAsync);

        // Prime the scanner to the current playhead, then apply the active tone
        // NOW (pre-roll, on the UI thread) so the rig is armed before the first
        // note — never leaves a freshly-added stage at default gain.
        _scanner.TryAdvance(_projectState.CurrentTimeMs, out _);
        _logger?.Info(AppLogCategory.Audio,
            $"RsTone: {driver} driving. baseTone='{schedule.BaseToneKey}', " +
            $"activeAtPlayhead='{_scanner.ActiveKey}', hasToneChanges={!schedule.IsEmpty}, " +
            $"presetKeys={_activePresets.Count}, manualChainNodes={_board.SnapshotNodeCount}.");
        ApplyToneKey(_scanner.ActiveKey);

        _projectState.PropertyChanged += _onProjectStateChanged;
        _driver = driver;
        IsDriving = true;
    }

    /// <summary>Restore the player's manual chain snapshot and unsubscribe.
    /// Idempotent — safe to call from every run-exit path.
    ///
    /// <para>Returns IMMEDIATELY: this runs on the UI thread (quit, pause-quit,
    /// song end), and both waiting on the apply worker and taking
    /// <c>_applyGate</c> block for the length of a native DSP apply — a song whose
    /// chart has a late tone change would freeze the window on the way to the
    /// results screen. The stop is signalled here; the wait + the restore apply
    /// happen on a background finisher (<see cref="RestoreCompletion"/>).</para></summary>
    public void EndRun()
    {
        // Only a RUN. Play Mode's teardown paths call this unconditionally, and
        // an editor tone preview is not theirs to stop.
        if (_driver != RsToneDriver.PlayModeRun) return;
        StopDriving();
    }

    /// <inheritdoc cref="EndRun" />
    /// <param name="restoreBoard">False only for <see cref="AbandonPreview" />: stop
    /// driving without rebuilding the charter's board.</param>
    private void StopDriving(bool restoreBoard = true)
    {
        if (!IsDriving) return;
        IsDriving = false;
        _driver = RsToneDriver.None;
        _projectState.PropertyChanged -= _onProjectStateChanged;

        var worker = _applyQueue.Detach();
        var released = _board.Release();
        _scanner = null;
        // Drop the HUD rig override so the tone label falls back to the chart's
        // own tone (or nothing) once the run ends.
        _toneHud?.ClearRig();
        // …and the same for any managed read-out, which would otherwise freeze on
        // the last tone it saw and claim a rig nobody is driving. Swallowed: a
        // read-out is never allowed to take a teardown down with it.
        try { DrivingStopped?.Invoke(); }
        catch (Exception ex)
        {
            _logger?.Warning(AppLogCategory.Audio, "RsTone: a DrivingStopped handler threw; ignored.", ex);
        }

        // Stop the worker before restoring so no apply races the restore.
        worker.Signal();
        _board.RestoreAfter(worker.Worker, worker.Cts, released, restoreBoard);
    }

    // ------------------------------------------------- editor tone preview

    /// <summary>
    ///     Dry-convert the OPEN PROJECT's own authored tone bodies
    ///     (<see cref="ChartProject.ToneDefinitions" />, what the Tone Designer
    ///     writes and the rscp <c>dcToneDefinitions</c> node carries) and report
    ///     whether the chart editor's tone preview can drive. Applies nothing.
    ///     <para>
    ///         Deliberately NOT cached: a project has a handful of tones, this is
    ///         called on a project/arrangement/tone-definition change rather than
    ///         per tick, and a cache key over live, editable JSON is a staleness
    ///         bug waiting to be written.
    ///     </para>
    ///     Never throws.
    /// </summary>
    public RsToneConversionSummary PrepareForProject(ChartProject? project, Arrangement? arrangement,
        IReadOnlyDictionary<string, string>? bodyEdits = null)
    {
        _previewArrangement = WeakRef(arrangement);
        LastPreviewSummary = BuildPreviewSummary(project, arrangement, bodyEdits);
        return LastPreviewSummary;
    }

    // bodyEdits: tone bodies the Tone designer holds unsaved, by tone key,
    // converted in place of the committed body so an edit is heard live.
    private RsToneConversionSummary BuildPreviewSummary(ChartProject? project, Arrangement? arrangement,
        IReadOnlyDictionary<string, string>? bodyEdits)
    {
        var dspAvailable = _chain is not NullDspChainService;

        if (project is null || arrangement is null || project.ToneDefinitions.Count == 0)
        {
            _previewPresets = new Dictionary<string, DcRigPreset>(StringComparer.OrdinalIgnoreCase);
            _previewReports = new Dictionary<string, ConversionReport>(StringComparer.OrdinalIgnoreCase);
            return new RsToneConversionSummary(false, dspAvailable, 0, 0, 0, Array.Empty<string>());
        }

        var defs = new List<PsarcToneDefinition>(project.ToneDefinitions.Count);
        foreach (var tone in project.ToneDefinitions)
        {
            var json = bodyEdits is not null && bodyEdits.TryGetValue(tone.Key, out var edited) ? edited : tone.Json;
            defs.Add(new PsarcToneDefinition(tone.Key, tone.Name, json));
        }

        var presets = new Dictionary<string, DcRigPreset>(StringComparer.OrdinalIgnoreCase);
        var reports = new Dictionary<string, ConversionReport>(StringComparer.OrdinalIgnoreCase);
        var volumes = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
        lock (_convertGate) _toneConverter.ConvertInto(defs, presets, reports, volumes);

        // Published by a single reference assignment, like the package cache: an
        // unsynchronized reader must never see a half-built dictionary. Levelled
        // from the meter's cache; the rest is measured off-thread (Levelling partial).
        lock (_convertGate) _previewPresets = LevelPreviewTones(presets, volumes, arrangement);
        _previewReports = reports;

        return RsToneSummaryBuilder.Build("the open project", arrangement, presets, reports, dspAvailable, _logger);
    }

    /// <summary>
    ///     Start the chart editor's tone preview: route the live guitar input
    ///     through the tone the PLAYHEAD sits in, and re-apply as the playhead
    ///     crosses each <c>ToneChange</c>. Returns false (and logs the reason)
    ///     when a Play Mode run owns the rig, when nothing was prepared, when the
    ///     build has no native DSP rig, or when the arrangement references no tone
    ///     this project defines — the toggle reads that as "unavailable" and shows
    ///     the reason rather than pretending to be on.
    /// </summary>
    public bool BeginPreview()
    {
        if (_driver == RsToneDriver.EditorPreview) return true;
        if (_driver is RsToneDriver.PlayModeRun or RsToneDriver.SongToneEdit)
        {
            _logger?.Info(AppLogCategory.Audio,
                $"RsTone: tone preview skipped — {_driver} owns the rig.");
            return false;
        }

        var arr = PreviewArrangement;
        if (arr is null)
        {
            _logger?.Info(AppLogCategory.Audio, "RsTone: tone preview skipped — no prepared arrangement.");
            return false;
        }
        if (_chain is NullDspChainService)
        {
            _logger?.Info(AppLogCategory.Audio,
                "RsTone: tone preview skipped — no native DSP rig (NullDspChainService). " +
                "The native DLL was built without the dca_engine_dsp_* ABI.");
            return false;
        }
        if (!LastPreviewSummary.HasTones)
        {
            _logger?.Info(AppLogCategory.Audio,
                "RsTone: tone preview skipped — this project defines no tone the arrangement references.");
            return false;
        }

        _activePresets = _previewPresets;
        _activeIsProjectSource = true;
        _activeReports = _previewReports;
        StartDriving(BuildSchedule(arr, _projectState.Beats), RsToneDriver.EditorPreview);
        return true;
    }

    /// <summary>Stop the editor tone preview and put the charter's own board back.
    /// Idempotent, and a no-op while anything else owns the rig.</summary>
    public void EndPreview()
    {
        if (_driver != RsToneDriver.EditorPreview) return;
        StopDriving();
    }

    /// <summary>
    /// Stops the editor preview WITHOUT restoring the charter's board. Only
    ///     for SHUTDOWN: the preview's owner is disposed after the audio engine, so a
    ///     restore there rebuilt the board into detached chains, every module refused
    ///     and logged twice — 76 % of a real log's warnings. The board the preview
    ///     replaced lives in the player's profile store, not in the chain, so nothing
    ///     is lost by not rebuilding a chain that is about to be destroyed. That is
    ///     only true because the tone session saves nothing while a song tone
    /// drives: <see cref="IsPlayersBoardDisplaced" /> stays true after
    ///     this, so the shutdown flush cannot save the song's tone in its place.
    /// </summary>
    public void AbandonPreview()
    {
        if (_driver != RsToneDriver.EditorPreview) return;
        StopDriving(restoreBoard: false);
    }

    /// <summary>
    ///     Re-arm the running editor preview against the chart as it stands NOW —
    ///     without touching the chain. Returns true when a tone was queued.
    ///
    ///     <para>
    ///         <b>Why this is not a stop + start.</b> A run's schedule is fixed
    ///         (nobody edits a chart mid-song), but the editor's is the thing being
    ///         AUTHORED: every marker placed, dragged or tempo-shifted changes it.
    ///         Going through <see cref="EndPreview" /> + <see cref="BeginPreview" />
    ///         to pick that up restores the charter's manual chain and rebuilds the
    ///         tone rig on top of it for every one of those gestures — audible, and
    ///         exactly the teardown <see cref="DcRigApplier" /> exists to avoid. All
    ///         that actually goes stale is the ms-resolved schedule, so all that is
    ///         rebuilt here is the scanner.
    ///     </para>
    ///     <para>
    ///         A rebuild that resolves to the tone already on the rig queues
    ///         nothing, so the common case (a marker moved somewhere the playhead
    ///         is not) costs one small list and no native call at all.
    ///     </para>
    ///     <para>
    ///         <paramref name="reapplyCurrentTone" /> is for the case the key
    ///         comparison cannot see: a tone BODY edited under an unchanged NAME.
    ///         The caller must have re-run <see cref="PrepareForProject" /> first —
    ///         that publishes new preset maps, and the apply worker reads the
    ///         reference captured at <see cref="BeginPreview" />, so this re-points
    ///         it. Without the re-point an edited tone converts perfectly and
    ///         reaches nothing.
    ///     </para>
    /// </summary>
    public bool RefreshPreviewSchedule(bool reapplyCurrentTone = false)
    {
        if (_driver != RsToneDriver.EditorPreview) return false;
        if (PreviewArrangement is not { } arr) return false;

        _activePresets = _previewPresets;
        _activeIsProjectSource = true;
        _activeReports = _previewReports;

        var scanner = new RsToneScanner(BuildSchedule(arr, _projectState.Beats));
        _scanner = scanner;
        scanner.TryAdvance(_projectState.CurrentTimeMs, out var key);

        if (string.IsNullOrEmpty(key)) return false;
        // Compare against what is ACTUALLY on the rig, not against the fresh
        // scanner's own base key — a new scanner starts at the base tone, so
        // every rebuild would otherwise re-apply while the playhead sits past a
        // tone change.
        if (!reapplyCurrentTone && string.Equals(key, _board.ActiveToneKey, StringComparison.Ordinal))
            return false;

        _applyQueue.RequestApply(key); // latest-wins, same as a boundary crossing
        return true;
    }

    // ----------------------------------------------------------------- tick

    private void OnProjectStatePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!IsDriving) return;
        if (!string.Equals(e.PropertyName, nameof(ProjectState.CurrentTimeMs), StringComparison.Ordinal)) return;

        if (_scanner is { } scanner && scanner.TryAdvance(_projectState.CurrentTimeMs, out var key))
            _applyQueue.RequestApply(key); // latest-wins; superseded requests dropped
    }

    internal void ApplyToneKey(string key)
    {
        // The maps of whoever is DRIVING (a run's package tones, or the editor
        // preview's project tones) — never the package cache directly, which the
        // other source may have replaced under us.
        var presets = _activePresets;
        var reports = _activeReports;

        if (string.IsNullOrEmpty(key) || !presets.TryGetValue(NormalizeKey(key), out var preset))
        {
            _logger?.Info(AppLogCategory.Audio,
                $"RsTone: no converted preset for tone '{key}'; keeping the current rig " +
                $"(available: {DescribeKeys(presets)}).");
            return;
        }

        // Under the board keeper's apply gate, which ORDERS this apply against
        // StopDriving's check-then-restore (see RsToneBoardKeeper).
        var previousKey = _board.ActiveToneKey;
        var result = _board.Apply(preset, key);
        _appliedGainDb = RsToneLevelling.TrailingGainDb(preset);
        _appliedAmpLevelDb = RsToneLevelling.AmpLevelDb(preset);

        var approximated = reports.TryGetValue(NormalizeKey(key), out var rep) &&
                           rep.ApproximatedCount + rep.SkippedCount > 0;
        // Publish the applied preset to the gameplay HUD so a switch is visible
        // even without input monitoring — the live proof that switching fires.
        _toneHud?.SetRig(key, approximated);

        if (result.NoOp && string.Equals(previousKey, key, StringComparison.OrdinalIgnoreCase))
        {
            // The same tone again (an arrangement switch that keeps it): correct, and quiet.
            _logger?.Debug(AppLogCategory.Audio, $"RsTone: '{key}' is already on the rig (unchanged).");
        }
        else if (result.NoOp)
        {
            _logger?.Info(AppLogCategory.Audio,
                $"RsTone: applied '{key}' but the DSP chain did not change (NoOp). If the rig should be " +
                "non-empty here, every native op no-oped — the DSP chain is likely not attached to a live engine.");
        }
        else
        {
            _logger?.Info(AppLogCategory.Audio,
                $"RsTone: applied '{key}' (+{result.Added}/-{result.Removed} nodes, {result.Moved} moved, {result.ParamsSet} params).");
        }

        // A package tone (a run's or a song-tone edit's) names its song; the
        // project's own tones (the preview maps) belong to no song.
        var song = _activeIsProjectSource ? null : _preparedSongIdentity;
        ActiveToneChanged?.Invoke(new ActiveToneInfo(key, approximated, song,
            song == null ? null : ResolvePackageToneKey(key)));
    }

    // ------------------------------------------------------------ levelling

    // <summary>
    // <b>Levelling.</b> A converted tone's trailing master gain starts as the
    //     converter's ESTIMATE (the static walker plus the per-voicing trim). After a
    //     prepare, the tones the arrangement plays are levelled by their RENDERED
    //     loudness (<see cref="RsToneLevelling" />): a tone the session has measured
    //     before is levelled at once; the rest are measured off every thread that
    //     matters, and the levelled maps are published when they land.
    //     <para>
    //         <b>A song never waits for it.</b> The measurement starts after the prepare
    //         has published (so <see cref="BeginRun" /> is never held back by it), and a
    //         tone that is already on the rig when its measurement lands GLIDES to the
    //         new level (<see cref="GlideDuration" />, small steps through the gain
    //         module's own per-block ramp) instead of jumping. A tone switch queued
    //         meanwhile always wins: a glide is only queued onto an EMPTY apply channel,
    //         and a glide in progress stops at the first newer request.
    //     </para>
    //     <para>
    //         The player's saved song-tone edits are never levelled: they are laid over
    //         the levelled conversions exactly as before (<see cref="OverlaySongEdits" />).
    //     </para>
    // </summary>

    private readonly RsToneLevelling _levelling;

    /// <summary>The levelling (the Rocksmith mix flips its in-game mode).</summary>
    public RsToneLevelling Levelling => _levelling;

    // The package's UNLEVELLED conversions and each tone's Rocksmith Volume, by
    // trimmed key and name; written under _convertGate by EnsureConverted.
    private Dictionary<string, DcRigPreset> _packageConverted = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, float> _packageVolumes = new(StringComparer.OrdinalIgnoreCase);

    // The same for the editor preview's project tones.
    private Dictionary<string, DcRigPreset> _previewConverted = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, float> _previewVolumes = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The trailing gain (dB) of the preset the worker last applied — where a
    /// glide starts from. Null before the first apply or for a preset with none.</summary>
    private float? _appliedGainDb;

    // ...and the output trim of its Rocksmith amp chain, which takes what the
    // trailing gain's ±24 dB cannot; glided with it.
    private float? _appliedAmpLevelDb;

    private Task _levellingTask = Task.CompletedTask;

    /// <summary>How long a live tone takes to glide to its measured level. Test seam.</summary>
    internal TimeSpan GlideDuration { get; set; } = TimeSpan.FromMilliseconds(1200);

    /// <summary>Largest single step of a glide (dB).</summary>
    internal const float GlideStepDb = 0.5f;

    /// <summary>Test seam: completes when the measurement started by the last prepare
    /// has landed and its levelled maps are published.</summary>
    internal Task LevellingCompletion => _levellingTask;

    /// <summary>
    ///     Levels the package tones <paramref name="arrangement" /> plays from the
    ///     meter's cache, publishes them (with the song's edits laid over), and starts
    ///     measuring whatever was not cached. Runs inside the prepare, on whichever
    ///     thread that is.
    /// </summary>
    private void LevelPackageTones(Arrangement arrangement, string? songIdentity)
    {
        Dictionary<string, DcRigPreset> converted;
        Dictionary<string, float> volumes;
        List<IReadOnlyList<DcRigModule>> pending;
        lock (_convertGate)
        {
            converted = _packageConverted;
            volumes = _packageVolumes;
            _songEdits.BasePresets = LevelIn(converted, volumes, arrangement, out pending);
        }

        OverlaySongEdits(songIdentity);
        if (pending.Count == 0) return;

        _levellingTask = Task.Run(async () =>
        {
            await _levelling.MeasureAsync(pending, CancellationToken.None).ConfigureAwait(false);
            lock (_convertGate)
            {
                // A newer package, or a newer arrangement, owns the maps now.
                if (!ReferenceEquals(_packageConverted, converted) ||
                    !ReferenceEquals(PreparedArrangement, arrangement))
                {
                    return;
                }

                _songEdits.BasePresets = LevelIn(converted, volumes, arrangement, out _);
            }

            OverlaySongEdits(_preparedSongIdentity);
            _logger?.Info(AppLogCategory.Audio,
                $"RsTone: {pending.Count} tone(s) measured and levelled by rendered loudness.");
            if (_driver == RsToneDriver.SongToneEdit || (_driver == RsToneDriver.PlayModeRun && !_preparedFromProject))
            {
                _activePresets = _presets;
                _activeReports = _reports;
                _applyQueue.RequestGlide(_board.ActiveToneKey);
            }
        });
    }

    /// <summary>The editor preview's half of <see cref="LevelPackageTones" />: the
    /// project's own tones, published as the preview maps. Called under
    /// <c>_convertGate</c>, which is also what makes the late publish below one step
    /// with its staleness check.</summary>
    private Dictionary<string, DcRigPreset> LevelPreviewTones(
        Dictionary<string, DcRigPreset> converted, Dictionary<string, float> volumes, Arrangement arrangement)
    {
        _previewConverted = converted;
        _previewVolumes = volumes;
        var levelled = LevelIn(converted, volumes, arrangement, out var pending);
        if (pending.Count == 0) return levelled;

        _levellingTask = Task.Run(async () =>
        {
            await _levelling.MeasureAsync(pending, CancellationToken.None).ConfigureAwait(false);
            lock (_convertGate)
            {
                // A newer prepare of the project's tones owns the preview maps now.
                if (!ReferenceEquals(_previewConverted, converted)) return;
                _previewPresets = LevelIn(converted, volumes, arrangement, out _);
            }

            _logger?.Info(AppLogCategory.Audio,
                $"RsTone: {pending.Count} project tone(s) measured and levelled by rendered loudness.");
            if (_driver == RsToneDriver.EditorPreview || (_driver == RsToneDriver.PlayModeRun && _preparedFromProject))
            {
                _activePresets = _previewPresets;
                _activeReports = _previewReports;
                _applyQueue.RequestGlide(_board.ActiveToneKey);
            }
        });
        return levelled;
    }

    private Dictionary<string, DcRigPreset> LevelIn(
        Dictionary<string, DcRigPreset> converted, Dictionary<string, float> volumes, Arrangement arrangement,
        out List<IReadOnlyList<DcRigModule>> pending)
    {
        // Only the tones the arrangement plays are levelled (and rendered); every
        // other tone of the source keeps its converted estimate.
        var levelled = _levelling.Level(Scope(converted, arrangement), volumes, out pending);
        foreach (var (key, preset) in converted) levelled.TryAdd(key, preset);
        return levelled;
    }

    /// <summary>
    ///     The tones the arrangement plays — every alias of each — which is the set a
    ///     tone's intended level is RELATIVE to (a lead part's tones against each other,
    ///     never against the bass part's), and the only tones worth a render.
    /// </summary>
    private static Dictionary<string, DcRigPreset> Scope(Dictionary<string, DcRigPreset> converted, Arrangement arrangement)
    {
        var played = new HashSet<DcRigPreset>(ReferenceEqualityComparer.Instance);
        foreach (var key in ReferencedToneKeys(arrangement))
        {
            if (converted.TryGetValue(NormalizeKey(key), out var p)) played.Add(p);
        }

        return converted.Where(kv => played.Contains(kv.Value))
            .ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    ///     Steps the live tone's trailing gain from where the last apply left it to its
    ///     level in the current maps, over <see cref="GlideDuration" />, in steps of at
    ///     most <see cref="GlideStepDb" />. Each step is an ordinary apply of the same
    ///     chain with one gain value changed (one native param set), and the gain module
    ///     ramps each across a block. Stops at the first newer request.
    /// </summary>
    private async Task GlideAsync(string key, ChannelReader<RsToneApplyRequest> reader, CancellationToken token)
    {
        if (!string.Equals(key, _board.ActiveToneKey, StringComparison.Ordinal)) return;
        if (!_activePresets.TryGetValue(NormalizeKey(key), out var target)) return;

        if (RsToneGlidePlan.For(target, _appliedGainDb, _appliedAmpLevelDb, GlideStepDb) is not { } plan)
        {
            ApplyToneKey(key);
            return;
        }

        var pause = GlideDuration / plan.Steps;
        for (var i = 1; i <= plan.Steps; i++)
        {
            if (reader.TryPeek(out _)) return; // a newer request owns the rig now
            _board.Apply(plan.PresetAt(target, i), toneKey: null, token);
            _appliedGainDb = plan.GainAt(i);
            if (plan.AmpMove != 0f) _appliedAmpLevelDb = plan.AmpAt(i);
            if (i < plan.Steps) await Task.Delay(pause, token).ConfigureAwait(false);
        }

        _logger?.Info(AppLogCategory.Audio,
            $"RsTone: '{key}' glided to its measured level ({plan.Start:+0.0;-0.0} → {plan.End:+0.0;-0.0} dB).");
    }

    // ------------------------------------------------------ song-tone edit

    // <summary>
    //     The song-tone EDIT: the pre-play screen hands the rig one of the song's
    //     tones, the player reshapes it, and the host saves the result for that song
    //     (<c>SongToneEditStore</c> — DotCharter's data, never the package).
    //     <para>
    //         <b>It is a third DRIVER, not a second owner.</b> The edit takes the rig
    //         exactly the way a run does — through <c>StartDriving</c>, so the
    //         player's own board is snapshotted ONCE and put back by the same
    //         generation-checked restore — with a schedule that never changes tone.
    //         A run that begins mid-edit takes the rig over from it the way it does
    //         from the editor's preview.
    //     </para>
    //     <para>
    //         <b>Saved edits REPLACE the conversion, per SONG.</b> A package's
    //         conversions are cached per package path, and one package (a
    //         shared multi-song archive) can hold hundreds of songs, so the edits
    //         cannot be baked into that cache: every prepare lays the prepared song's
    //         edits over a copy of it (<see cref="OverlaySongEdits" />), under the
    //         tone's key and every name alias that pointed at the converted preset,
    //         with an empty report — the player built it, so nothing is approximated.
    //     </para>
    // </summary>

    private string _editingTone = "";

    /// <summary>True while a song tone is held on the rig for editing.</summary>
    public bool IsEditingTone => _driver == RsToneDriver.SongToneEdit;

    /// <summary>The tone being edited, as the caller named it; empty when none.</summary>
    public string EditingTone => IsEditingTone ? _editingTone : "";

    /// <summary>
    ///     The package's own key for a tone the chart names by key OR by name —
    ///     what an edit is saved under, so it is found again whichever the chart
    ///     used. Null when the prepared package has no such tone.
    /// </summary>
    public string? ResolvePackageToneKey(string tone) => _songEdits.ResolvePackageToneKey(tone);

    /// <summary>
    ///     Put one of the prepared song's tones on the rig for editing: the
    ///     player's board is snapshotted and the tone (its saved edit if it has
    ///     one, else its conversion) applied. Returns false — and changes nothing —
    ///     while a run owns the rig, before the song's tones have converted, on a
    ///     build with no native rig, for an own chart, or for a tone the song does
    ///     not have. Editing a second tone hands the rig straight across.
    /// </summary>
    public bool BeginToneEdit(string tone)
    {
        if (_driver == RsToneDriver.PlayModeRun)
        {
            _logger?.Info(AppLogCategory.Audio, "RsTone: tone edit refused — a Play Mode run owns the rig.");
            return false;
        }
        if (_chain is NullDspChainService || _prepareInFlight is { IsCompleted: false } ||
            _preparedFromProject || _convertedPsarcPath is null)
        {
            _logger?.Info(AppLogCategory.Audio,
                "RsTone: tone edit refused — no package tones are prepared (or no native rig).");
            return false;
        }

        var presets = _presets;
        if (string.IsNullOrWhiteSpace(tone) || !presets.ContainsKey(NormalizeKey(tone)))
        {
            _logger?.Info(AppLogCategory.Audio, $"RsTone: tone edit refused — no converted preset for '{tone}'.");
            return false;
        }

        if (_driver is RsToneDriver.EditorPreview or RsToneDriver.SongToneEdit) StopDriving();

        _activePresets = presets;
        _activeIsProjectSource = false;
        _activeReports = _reports;
        _editingTone = tone;
        StartDriving(new RsToneSchedule(tone, new List<(double, string)>()), RsToneDriver.SongToneEdit);
        return true;
    }

    /// <summary>Stop editing and put the player's own board back. Idempotent, and
    /// a no-op while anything else owns the rig.</summary>
    public void EndToneEdit()
    {
        if (_driver != RsToneDriver.SongToneEdit) return;
        StopDriving();
        _editingTone = "";
    }

    /// <summary>
    ///     Re-apply the edited tone from the CURRENT maps — after a reset dropped
    ///     its edit and a re-prepare published the conversion again. Returns true
    ///     when an apply was queued.
    /// </summary>
    public bool ReapplyEditedTone()
    {
        if (_driver != RsToneDriver.SongToneEdit || _editingTone.Length == 0) return false;
        _activePresets = _presets;
        _activeIsProjectSource = false;
        _activeReports = _reports;
        if (!_applyQueue.IsRunning) return false;
        _applyQueue.RequestApply(_editingTone);
        return true;
    }

    /// <summary>The cached conversions with <paramref name="songIdentity" />'s saved
    /// edits laid over a COPY, published as the maps a run and an edit apply from.</summary>
    private void OverlaySongEdits(string? songIdentity)
    {
        lock (_convertGate)
        {
            IReadOnlyDictionary<string, DcRigPreset> edits;
            try
            {
                edits = string.IsNullOrWhiteSpace(songIdentity)
                    ? new Dictionary<string, DcRigPreset>()
                    : SongTonesSource(songIdentity!);
            }
            catch (Exception ex)
            {
                _logger?.Warning(AppLogCategory.Audio, $"RsTone: reading the edited tones of '{songIdentity}' failed.", ex);
                edits = new Dictionary<string, DcRigPreset>();
            }

            (_presets, _reports) = _songEdits.Overlay(songIdentity, edits);
        }
    }
}
