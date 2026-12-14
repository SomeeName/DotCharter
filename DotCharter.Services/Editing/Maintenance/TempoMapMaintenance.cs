// TempoMapMaintenance: the tempo map - beat insert/remove, measures at start/end, grid alignment, the beat-map lock and the default start silence.
using System.Globalization;
using DotCharter.Localization;
using DotCharter.Services.Editing.Tempo;
using DotCharter.Services.Import.Audio;
using DotCharter.Services.Session;
using DotCharter.Services.State;

namespace DotCharter.Services.Editing.Maintenance;

// Tempo-map / timeline surface: each verb clones the project, edits the AFTER copy and
// records one ProjectSnapshotAction. The grid arithmetic is TempoMapBeats; moving the
// chart's positions with the grid is ChartProjectPositions; Add silence is ProjectSilencePadder.

public interface ITempoMapMaintenance
{
    CommandResult SetDefaultStartSilence(double seconds);

    /// <summary>Pads <paramref name="seconds" /> of silence at the start; the result says what happened or why nothing did.</summary>
    Task<CommandResult> AddSilenceAtBeginningAsync(double seconds);

    /// <summary>Pads <paramref name="seconds" /> of silence at the end; the result says what happened or why nothing did.</summary>
    Task<CommandResult> AddSilenceAtEndAsync(double seconds);

    /// <summary>Pads or cuts the silence at the start so the first downbeat lands exactly on
    /// <paramref name="seconds" />, adding whole measures when a cut would reach the music; one undo step.</summary>
    Task<CommandResult> PutFirstBeatAtAsync(double seconds);

    /// <summary>Prepends whole measures before the first beat and shifts the chart; whole measures, so no downbeat goes off-beat.</summary>
    CommandResult AddMeasuresAtStart(int measureCount);

    /// <summary>Appends whole measures after the last beat so the RS END phrase has a bar; shifts nothing.</summary>
    CommandResult AddMeasuresAtEnd(int measureCount);

    CommandResult InsertBeatAtPlayhead();

    CommandResult RemoveBeatAtPlayhead();

    /// <summary>Tempo map ▸ Anchor every measure: the first beat of every measure becomes an anchor; one undo step, no beat moves.</summary>
    CommandResult AnchorEveryMeasure();

    /// <summary>Tempo map ▸ Remove all anchors: every beat loses its anchor flag; one undo step, no beat moves.</summary>
    CommandResult RemoveAllAnchors();

    /// <summary>Inserts whole measures before the measure that holds the playhead, at
    /// <paramref name="tempo" /> (null: that measure's time signature and tempo), and shifts
    /// everything after it, as one undo step.</summary>
    CommandResult InsertMeasuresAtPlayhead(int measureCount, MeasureInsertTempo? tempo = null);

    /// <summary>The time signature and tempo of the measure that holds the playhead, the
    /// default of <see cref="InsertMeasuresAtPlayhead" />; null with no bar there.</summary>
    MeasureInsertTempo? PlayheadBarTempo();

    /// <summary>Tempo map ▸ Align beat grid to notes: moves every beat by
    /// <paramref name="offsetMs" /> while every timed element keeps its absolute
    /// time, as one undo step. False (and a status message) when refused — no
    /// chart, a locked beat map, nothing to move.</summary>
    CommandResult AlignBeatGridToNotes(double offsetMs);

    /// <summary>Shift+drag on a beat marker: the same move as
    /// <see cref="AlignBeatGridToNotes" />, after the shared 0:00 check
    /// (<see cref="Tempo.BeatGridShift.LimitAtZero" />) — an earlier move stops
    /// where the first beat reaches 0:00 and the status line says so.</summary>
    CommandResult MoveBeatGrid(double offsetMs);

    /// <summary>Flips <see cref="ChartProject.IsBeatMapLocked" /> and returns the
    /// new state. Marks the project dirty — the flag is persisted, so the toggle
    /// is a document change the undo history cannot represent.</summary>
    CommandResult ToggleBeatMapLock();
}

public sealed class TempoMapMaintenance : ITempoMapMaintenance, IProjectSilencePadding
{
    private readonly IConfigurationService _configService;
    private readonly IHistoryService _historyService;
    private readonly IAppLogger _logger;
    private readonly IProjectSessionService _projectSession;
    private readonly ProjectState _projectState;
    private readonly ILocalizationService _localization;
    private readonly ChartSnapshotUndo _undo;

    /// <summary>Tempo map ▸ Add silence, with its audio reload.</summary>
    private readonly ProjectSilencePadder _silencePadder;
    private readonly BeatGridMoveCommands _beatGridMoves;
    private readonly BeatAnchorCommands _beatAnchors;

    public TempoMapMaintenance(
        IChartEditorSurface chartEditor,
        IConfigurationService configService,
        IHistoryService historyService,
        IAppLogger logger,
        IProjectSessionService projectSession,
        ProjectState projectState,
        ILocalizationService localization,
        IAudioSilenceSplicer? silenceSplicer = null)
    {
        _configService = configService;
        _historyService = historyService;
        _logger = logger;
        _projectSession = projectSession;
        _projectState = projectState;
        _localization = localization;
        _undo = new ChartSnapshotUndo(projectState, chartEditor, logger);
        _silencePadder = new ProjectSilencePadder(projectState, projectSession, historyService, logger,
            silenceSplicer, (before, after) => new ChartSnapshotUndo.ProjectSnapshotAction(_undo, before, after, _undo.GetActiveArrangementIndex(),
                _undo.GetActiveLevelIndex(), _undo.GetActiveVocalTrackIndex()));
        _beatGridMoves = new BeatGridMoveCommands(projectState, historyService, logger,
            (before, after) => new ChartSnapshotUndo.ProjectSnapshotAction(_undo, before, after, _undo.GetActiveArrangementIndex(),
                _undo.GetActiveLevelIndex(), _undo.GetActiveVocalTrackIndex()));
        _beatAnchors = new BeatAnchorCommands(projectState, historyService, logger,
            (before, after) => new ChartSnapshotUndo.ProjectSnapshotAction(_undo, before, after, _undo.GetActiveArrangementIndex(),
                _undo.GetActiveLevelIndex(), _undo.GetActiveVocalTrackIndex()));
    }

    private string L(string key) => _localization[key];

    private string L(string key, params object[] args) => _localization.Format(key, args);

    public CommandResult SetDefaultStartSilence(double seconds)
    {
        var sanitized = DefaultStartSilence.Write(_configService, seconds);
        _logger.Info(AppLogCategory.Settings,
            $"Updated default start silence to {sanitized:0.###} seconds.");
        return CommandResult.Done("Status_DefaultStartSilenceUpdated", sanitized);
    }

    /// <summary>
    ///     Flips the beat-map lock; the result's key names the new state.
    ///     <para>
    ///         It lives here rather than in the menu view-model because the flag
    ///         is PERSISTED — <c>RscpWriter</c> emits <c>dcBeatMapLocked</c> and
    ///         <c>RscpHeaderParser</c> reads it back — so toggling it changes the
    ///         project relative to the file on disk and has to say so. It cannot
    ///         say so with a history node: the menu checkmark reads the flag
    ///         directly and an undo would leave it stale, so this is precisely the
    ///         <c>IProjectSessionService.MarkProjectDirty</c> case, "a
    ///         change the history cannot represent". Recording nothing meant
    ///         locking a chart and closing it raised no unsaved-changes prompt and
    ///         dropped the lock, leaving the next session's tempo verbs free to
    ///         move a grid the charter had deliberately pinned.
    ///     </para>
    /// </summary>
    public CommandResult ToggleBeatMapLock()
    {
        var project = _projectState.ActiveProject;
        if (project == null) return CommandResult.NoChartLoaded();

        project.IsBeatMapLocked = !project.IsBeatMapLocked;
        _projectSession.MarkProjectDirty();
        _logger.Info(AppLogCategory.Events, $"Beat map lock toggled. IsLocked={project.IsBeatMapLocked}.");
        return CommandResult.Done(project.IsBeatMapLocked ? "Status_BeatMapLocked" : "Status_BeatMapUnlocked");
    }

    public CommandResult AnchorEveryMeasure() => _beatAnchors.AnchorEveryMeasure();

    public CommandResult RemoveAllAnchors() => _beatAnchors.RemoveAllAnchors();

    public Task<CommandResult> AddSilenceAtBeginningAsync(double seconds) => _silencePadder.AddSilenceAsync(seconds, atStart: true);

    public Task<CommandResult> AddSilenceAtEndAsync(double seconds) => _silencePadder.AddSilenceAsync(seconds, atStart: false);

    public Task<CommandResult> PutFirstBeatAtAsync(double seconds) => _silencePadder.PutFirstBeatAtAsync(seconds);

    /// <inheritdoc />
    public Task<CommandResult> AddSilenceAsync(double seconds, bool atStart) => _silencePadder.AddSilenceAsync(seconds, atStart);

    /// <summary>The audio reload, and any stem alignment, the last Add silence step, undo or redo started.</summary>
    internal Task SilenceAudioSettled => _silencePadder.PendingAudioReload;

    /// <summary>
    ///     Prepends whole measures before the first beat.
    ///     <para>
    ///         The unit is MEASURES, matching <see cref="AddMeasuresAtEnd" /> —
    ///         and it is not only for symmetry. This verb shifts the ENTIRE chart
    ///         along the grid, so a count that is not a whole number of bars
    ///         moves every downbeat in the song onto an off-beat. The old
    ///         beat-counted form defaulted to 4 for exactly that reason.
    ///     </para>
    /// </summary>
    public CommandResult AddMeasuresAtStart(int measureCount)
    {
        var project = _projectState.ActiveProject;
        if (project == null) return CommandResult.NoChartLoaded();

        if (project.IsBeatMapLocked) return CommandResult.BeatMapLocked();

        if (measureCount <= 0 || project.Beats.Count == 0) return CommandResult.NothingToDo("Status_TempoMapOperationNoChange");

        // Beats before 0:00 sit before the audio, and Rocksmith's beat list cannot
        // hold them. The owner's rule: add only the whole
        // measures that fit, and say so; add nothing when none fit.
        var requested = measureCount;
        measureCount = Math.Min(measureCount, TempoMapBeats.MeasuresThatFitBeforeFirstBeat(project));
        if (measureCount <= 0)
        {
            var firstBeatSeconds = (project.Beats[0].Time / 1000.0).ToString("0.00", CultureInfo.CurrentCulture);
            return CommandResult.NothingToDo("Status_NoRoomBeforeFirstBeat", firstBeatSeconds).AsWarning();
        }

        var beatCount = measureCount * Math.Max(1, project.Beats[0].BeatsInMeasure);

        try
        {
            var arrangementIndex = _undo.GetActiveArrangementIndex();
            var levelIndex = _undo.GetActiveLevelIndex();
            var vocalTrackIndex = _undo.GetActiveVocalTrackIndex();
            var before = ChartSnapshotUndo.CloneProject(project);
            var after = ChartSnapshotUndo.CloneProject(project);

            TempoMapBeats.PrependBeats(after, beatCount);
            ChartProjectPositions.ShiftAll(after, new FractionalPosition(beatCount));

            _historyService.Do(new ChartSnapshotUndo.ProjectSnapshotAction(_undo, before, after, arrangementIndex, levelIndex,
                vocalTrackIndex));
            _logger.Info(AppLogCategory.Editing,
                $"Added {measureCount} measure(s) ({beatCount} beat(s)) at the start of the timeline.");
            return measureCount < requested
                ? CommandResult.Done("Status_MeasuresAddedAtStartClamped", measureCount, requested, beatCount).AsWarning()
                : CommandResult.Counted(CommandOutcome.Done, "Status_MeasuresAddedAtStartOne",
                    "Status_MeasuresAddedAtStart", measureCount, beatCount);
        }
        catch (Exception ex)
        {
            _logger.Error(AppLogCategory.Editing, "Add measures at start failed.", ex);
            return CommandResult.Failed("Status_AddBeatsFailed", ex.Message);
        }
    }

    /// <summary>
    ///     Appends whole measures to the END of the beat grid, continuing the
    ///     last beat's tempo and time signature.
    ///     <para>
    ///         The reason this verb exists: RS-XML's LAST phrase is the END
    ///         marker and may not contain notes, so a chart whose final measure
    ///         still plays has nowhere to put it. Every fix by hand — drag the
    ///         last beat, insert-at-playhead four times — moves content that was
    ///         already correct.
    ///     </para>
    ///     <para>
    ///         Nothing follows the last beat, so unlike
    ///         <see cref="AddMeasuresAtStart" /> and <see cref="InsertBeatAtPlayhead" />
    ///         this shifts NO positions: appending is the one tempo-map edit that
    ///         cannot move a note. It still goes through
    ///         <c>ProjectSnapshotAction</c> like every sibling here, so one undo
    ///         takes it back.
    ///     </para>
    /// </summary>
    public CommandResult AddMeasuresAtEnd(int measureCount)
    {
        var project = _projectState.ActiveProject;
        if (project == null) return CommandResult.NoChartLoaded();

        if (project.IsBeatMapLocked) return CommandResult.BeatMapLocked();

        if (measureCount <= 0 || project.Beats.Count == 0) return CommandResult.NothingToDo("Status_TempoMapOperationNoChange");

        try
        {
            var arrangementIndex = _undo.GetActiveArrangementIndex();
            var levelIndex = _undo.GetActiveLevelIndex();
            var vocalTrackIndex = _undo.GetActiveVocalTrackIndex();
            var before = ChartSnapshotUndo.CloneProject(project);
            var after = ChartSnapshotUndo.CloneProject(project);

            var added = TempoMapBeats.AppendMeasures(after, measureCount);

            _historyService.Do(new ChartSnapshotUndo.ProjectSnapshotAction(_undo, before, after, arrangementIndex, levelIndex,
                vocalTrackIndex));

            // The grid may now run past the audio, which is legal and often
            // exactly what is wanted (an END phrase in the fade-out) — but it is
            // never a surprise the charter should have to discover.
            var endMs = after.Beats[^1].Time;
            var audioMs = _projectState.TotalAudioLengthMs;
            _logger.Info(AppLogCategory.Editing,
                $"Added {measureCount} measure(s) ({added} beat(s)) at the end of the timeline. " +
                $"Grid now ends at {endMs:0}ms, audio at {audioMs:0}ms.");
            return audioMs > 0 && endMs > audioMs
                ? CommandResult.Counted(CommandOutcome.Done, "Status_MeasuresAddedAtEndPastAudioOne",
                    "Status_MeasuresAddedAtEndPastAudio", measureCount, added)
                : CommandResult.Counted(CommandOutcome.Done, "Status_MeasuresAddedAtEndOne", "Status_MeasuresAddedAtEnd",
                    measureCount, added);
        }
        catch (Exception ex)
        {
            _logger.Error(AppLogCategory.Editing, "Add measures at end failed.", ex);
            return CommandResult.Failed("Status_AddBeatsFailed", ex.Message);
        }
    }

    public CommandResult AlignBeatGridToNotes(double offsetMs) => _beatGridMoves.AlignBeatGridToNotes(offsetMs);

    public CommandResult MoveBeatGrid(double offsetMs) => _beatGridMoves.MoveBeatGrid(offsetMs);

    /// <summary>
    /// Inserts a new beat at the playhead. Mirrors RsCharter's <c>BeatsService.addBeat()</c>:
    /// shifts every chart position with <c>BeatId &gt;= pivot</c> by +1, shifts beats[pivot..]
    /// time forward by one beat interval, then inserts a duplicated beat at <c>pivot</c>.
    /// Every bar line stays where it was: the bar that holds the pivot is one beat longer and
    /// carries its new length as its signature (<see cref="TempoMapBeats.RelabelBarAt" />, 4/4
    /// becomes 5/4), so every other bar and the linked-measure groups after it are untouched.
    /// </summary>
    public CommandResult InsertBeatAtPlayhead()
    {
        var project = _projectState.ActiveProject;
        if (project == null) return CommandResult.NoChartLoaded();
        if (project.IsBeatMapLocked) return CommandResult.BeatMapLocked();
        if (project.Beats.Count == 0) return CommandResult.NothingToDo("Status_TempoMapOperationNoChange");

        var pivot = TempoMapBeats.NearestBeatIndex(project.Beats, _projectState.CurrentTimeMs);
        // Clamp so we always have a valid surrounding beat to derive the
        // interval from (we use the gap between pivot and pivot+1, or pivot-1
        // and pivot if we're at the end).
        if (pivot < 0) pivot = 0;
        if (pivot >= project.Beats.Count) pivot = project.Beats.Count - 1;

        try
        {
            var arrangementIndex = _undo.GetActiveArrangementIndex();
            var levelIndex = _undo.GetActiveLevelIndex();
            var vocalTrackIndex = _undo.GetActiveVocalTrackIndex();
            var before = ChartSnapshotUndo.CloneProject(project);
            var after = ChartSnapshotUndo.CloneProject(project);

            TempoMapBeats.InsertBeat(after, pivot);

            _historyService.Do(new ChartSnapshotUndo.ProjectSnapshotAction(_undo, before, after, arrangementIndex, levelIndex,
                vocalTrackIndex));
            _logger.Info(AppLogCategory.Editing, $"Inserted new beat at index {pivot}.");
            return CommandResult.Done("Status_BeatInserted", pivot);
        }
        catch (Exception ex)
        {
            _logger.Error(AppLogCategory.Editing, "Insert beat at playhead failed.", ex);
            return CommandResult.Failed("Status_InsertBeatFailed", ex.Message);
        }
    }

    /// <summary>
    /// Removes the beat closest to the playhead. Mirrors RsCharter's
    /// <c>BeatsService.removeBeat()</c>: deletes any chart content at <c>BeatId == pivot</c>,
    /// shifts remaining content with <c>BeatId &gt; pivot</c> back by -1, shifts beats[pivot+1..]
    /// time backward, and removes the beat marker. The bar that held it is one beat shorter
    /// (4/4 becomes 3/4) and every other bar line stays. Removing the only beat of a one-beat
    /// bar removes that bar: the bars around it keep their lengths.
    /// </summary>
    public CommandResult RemoveBeatAtPlayhead()
    {
        var project = _projectState.ActiveProject;
        if (project == null) return CommandResult.NoChartLoaded();
        if (project.IsBeatMapLocked) return CommandResult.BeatMapLocked();
        if (project.Beats.Count <= 1) return CommandResult.NothingToDo("Status_TempoMapOperationNoChange");

        var pivot = TempoMapBeats.NearestBeatIndex(project.Beats, _projectState.CurrentTimeMs);
        if (pivot < 0) pivot = 0;
        if (pivot >= project.Beats.Count) pivot = project.Beats.Count - 1;

        try
        {
            var arrangementIndex = _undo.GetActiveArrangementIndex();
            var levelIndex = _undo.GetActiveLevelIndex();
            var vocalTrackIndex = _undo.GetActiveVocalTrackIndex();
            var before = ChartSnapshotUndo.CloneProject(project);
            var after = ChartSnapshotUndo.CloneProject(project);

            TempoMapBeats.RemoveBeat(after, pivot);

            _historyService.Do(new ChartSnapshotUndo.ProjectSnapshotAction(_undo, before, after, arrangementIndex, levelIndex,
                vocalTrackIndex));
            _logger.Info(AppLogCategory.Editing, $"Removed beat at index {pivot}.");
            return CommandResult.Done("Status_BeatRemoved", pivot);
        }
        catch (Exception ex)
        {
            _logger.Error(AppLogCategory.Editing, "Remove beat at playhead failed.", ex);
            return CommandResult.Failed("Status_RemoveBeatFailed", ex.Message);
        }
    }

    /// <summary>
    ///     Tempo map ▸ Insert measures at playhead: whole bars before the bar that holds
    ///     the playhead, at that bar's beat spacing and time signature. Everything from that
    ///     bar on moves back by the same number of beats, so every later bar line keeps its
    ///     beat; one <c>ProjectSnapshotAction</c>, like every sibling here.
    /// </summary>
    public MeasureInsertTempo? PlayheadBarTempo()
    {
        var project = _projectState.ActiveProject;
        if (project == null || project.Beats.Count == 0) return null;
        var barStart = TempoMapBeats.BarLineAtOrBefore(project.Beats,
            TempoMapBeats.BeatAtOrBefore(project.Beats, _projectState.CurrentTimeMs));
        return barStart < 0 ? null : TempoMapBeats.BarTempo(project, barStart);
    }

    public CommandResult InsertMeasuresAtPlayhead(int measureCount, MeasureInsertTempo? tempo = null)
    {
        var project = _projectState.ActiveProject;
        if (project == null) return CommandResult.NoChartLoaded();

        if (project.IsBeatMapLocked) return CommandResult.BeatMapLocked();

        var barStart = TempoMapBeats.BarLineAtOrBefore(project.Beats,
            TempoMapBeats.BeatAtOrBefore(project.Beats, _projectState.CurrentTimeMs));
        if (measureCount <= 0 || barStart < 0) return CommandResult.NothingToDo("Status_TempoMapOperationNoChange");

        try
        {
            var arrangementIndex = _undo.GetActiveArrangementIndex();
            var levelIndex = _undo.GetActiveLevelIndex();
            var vocalTrackIndex = _undo.GetActiveVocalTrackIndex();
            var before = ChartSnapshotUndo.CloneProject(project);
            var after = ChartSnapshotUndo.CloneProject(project);

            var chosen = tempo is { BeatsPerMeasure: > 0, NoteDenominator: > 0, Bpm: > 0 } picked ? picked
                : TempoMapBeats.BarTempo(after, barStart);
            var added = TempoMapBeats.InsertMeasuresBefore(after, barStart, measureCount, chosen);
            ChartProjectPositions.ShiftFromBeat(after, barStart, added);

            _historyService.Do(new ChartSnapshotUndo.ProjectSnapshotAction(_undo, before, after, arrangementIndex, levelIndex,
                vocalTrackIndex));
            _logger.Info(AppLogCategory.Editing,
                $"Inserted {measureCount} measure(s) ({added} beat(s)) of {chosen.BeatsPerMeasure}/{chosen.NoteDenominator} " +
                $"at {chosen.Bpm:0.##} BPM before beat {barStart}.");
            return CommandResult.Counted(CommandOutcome.Done, "Status_MeasuresInsertedAtPlayheadOne",
                "Status_MeasuresInsertedAtPlayhead", measureCount, added);
        }
        catch (Exception ex)
        {
            _logger.Error(AppLogCategory.Editing, "Insert measures at playhead failed.", ex);
            return CommandResult.Failed("Status_AddBeatsFailed", ex.Message);
        }
    }
}
