// StructureMaintenance: copying a song's STRUCTURE — its section and phrase
// markers — from the arrangement being charted onto the others.
using DotCharter.Services.Editing.ChordShapes;
using DotCharter.Services.Editing.Fingering;
using DotCharter.Services.Editing.Improvement;
using DotCharter.Services.Editing.Structure;
using DotCharter.Services.Editing.Sync;
using DotCharter.Services.State;

namespace DotCharter.Services.Editing.Maintenance;

public interface IStructureMaintenance
{
    /// <summary>
    ///     Copies the active arrangement's section / phrase markers onto every
    ///     other arrangement. MERGE, not replace — safe to run twice. With <paramref name="fitToTarget" /> the copied markers
    ///     are first fitted to each target's notes (<c>StructureCopyFit</c>) and every change is logged.
    /// </summary>
    CommandResult CopyStructureToOtherArrangements(bool fitToTarget = false);

    /// <summary>
    ///     Carries one arrangement's charting work onto another wherever the two
    ///     play the same sounds. OVERWRITES the target's shared sounds; one undo
    ///     step. See <see cref="ArrangementSoundSync" /> for the matching rule; <paramref name="options" /> pick the kinds
    ///     of work and the range (left out, everything over the whole song).
    /// </summary>
    ArrangementSyncOutcome SyncArrangement(Arrangement source, Arrangement target, ArrangementSyncOptions? options = null);
}

/// <summary>What <see cref="IStructureMaintenance.SyncArrangement" /> changed, and the line the status bar shows for it.</summary>
public sealed record ArrangementSyncOutcome(ArrangementSyncSummary Summary, CommandResult Result);

public sealed class StructureMaintenance : IStructureMaintenance
{
    private readonly IChartEditorSurface _chartEditor;
    private readonly IConfigurationService _configService;
    private readonly IHistoryService _historyService;
    private readonly ILevelGenerationService _levelGenerationService;
    private readonly IAppLogger _logger;
    private readonly IChordNamingPolicy _policy;
    private readonly ProjectState _projectState;
    private readonly ChartSnapshotUndo _undo;

    public StructureMaintenance(
        IChartEditorSurface chartEditor,
        IConfigurationService configService,
        IHistoryService historyService,
        ILevelGenerationService levelGenerationService,
        IAppLogger logger,
        ProjectState projectState,
        IChordNamingPolicy policy)
    {
        _policy = policy;
        _chartEditor = chartEditor;
        _configService = configService;
        _historyService = historyService;
        _levelGenerationService = levelGenerationService;
        _logger = logger;
        _projectState = projectState;
        _undo = new ChartSnapshotUndo(projectState, chartEditor, logger);
    }

    /// <summary>
    ///     Copies the active arrangement's section / phrase markers onto every
    ///     other arrangement in the project.
    ///     <para>
    ///         A song's structure is a property of the SONG, not of one
    ///         arrangement — the chorus starts where the chorus starts whether
    ///         you are looking at Lead or Bass. The event dialog can already fan
    ///         a single marker out to several arrangements, but only if the box
    ///         was ticked at the time, and a charter who works through the whole
    ///         song on Lead first has no way back: the others end up with
    ///         nothing, and RS-XML needs phrases on all of them.
    ///     </para>
    ///     <para>
    ///         MERGE, never replace. A marker the target already has at that
    ///         position is overwritten; one it has that the source does not is
    ///         left alone. So it is safe to run twice, and safe to run after the
    ///         other arrangements have structure of their own.
    ///     </para>
    ///     <para>
    ///         <see cref="PhraseInfo" /> travels with the phrases that reference
    ///         it — the solo flag is keyed by phrase NAME, so a phrase copied
    ///         without it would silently stop being a solo on the target.
    ///     </para>
    /// </summary>
    /// <returns>The status line; when done, its first argument is how many markers were written across all targets.</returns>
    public CommandResult CopyStructureToOtherArrangements(bool fitToTarget = false)
    {
        var project = _projectState.ActiveProject;
        var source = _projectState.ActiveArrangement;
        if (project == null || source == null) return CommandResult.NothingToDo("Status_NoArrangementSelected");

        var sourceIndex = project.Arrangements.IndexOf(source);
        if (sourceIndex < 0 || project.Arrangements.Count < 2) return CommandResult.NothingToDo("Status_CopyStructureNoTargets");

        if (source.EventPoints.Count == 0 && PhraseMarkers.All(source).Count == 0)
            return CommandResult.NothingToDo("Status_CopyStructureNothingToCopy");

        try
        {
            var arrangementIndex = _undo.GetActiveArrangementIndex();
            var levelIndex = _undo.GetActiveLevelIndex();
            var vocalTrackIndex = _undo.GetActiveVocalTrackIndex();
            var before = ChartSnapshotUndo.CloneProject(project);
            var after = ChartSnapshotUndo.CloneProject(project);

            var written = 0;
            var targets = 0;
            var afterSource = after.Arrangements[sourceIndex];
            for (var i = 0; i < after.Arrangements.Count; i++)
            {
                if (i == sourceIndex) continue;
                targets++;
                if (fitToTarget)
                {
                    var report = new List<string>();
                    written += StructureCopyFit.CopyFitted(_policy, after, afterSource, after.Arrangements[i], _configService.LoadAppConfig(), report);
                    foreach (var line in report)
                        _logger.Info(AppLogCategory.Editing, $"Copy structure, fitted to '{after.Arrangements[i].Name}': {line}");
                }
                else
                {
                    written += MergeStructureInto(afterSource, after.Arrangements[i]);
                }
            }

            if (written == 0) return CommandResult.NothingToDo("Status_CopyStructureAlreadyMatched");

            _historyService.Do(new ChartSnapshotUndo.ProjectSnapshotAction(_undo, before, after, arrangementIndex, levelIndex,
                vocalTrackIndex));
            _chartEditor.RequestRedraw();
            _logger.Info(AppLogCategory.Editing,
                $"Copied structure from '{source.Name}' to {targets} arrangement(s): {written} marker(s) written " +
                $"from {source.EventPoints.Count} source marker(s).");
            return CommandResult.Done("Status_CopyStructureApplied", written, targets) with { Severity = StatusSeverity.Success };
        }
        catch (Exception ex)
        {
            _logger.Error(AppLogCategory.Editing, "Copy structure to other arrangements failed.", ex);
            return CommandResult.Failed("Status_CopyStructureFailed", ex.Message);
        }
    }

    /// <summary>
    ///     Writes <paramref name="source" />'s markers into <paramref name="target" />
    ///     and returns how many actually changed something. Visible for testing.
    /// </summary>
    internal static int MergeStructureInto(Arrangement source, Arrangement target) =>
        StructureMarkerMerge.MergeInto(source, target);

    /// <summary>
    ///     Carries the charting work done on <paramref name="source" /> over to
    ///     <paramref name="target" />, wherever the two play the same thing.
    ///     <para>
    ///         The rule and its reasoning live in
    ///         <see cref="ArrangementSoundSync" />; this is the undoable wrapper.
    ///         It goes through <c>ProjectSnapshotAction</c> like every other
    ///         multi-arrangement verb here, so one Ctrl+Z takes the whole sync
    ///         back — which is what makes an OVERWRITE safe to offer.
    ///     </para>
    /// </summary>
    public ArrangementSyncOutcome SyncArrangement(Arrangement source, Arrangement target,
        ArrangementSyncOptions? options = null)
    {
        var project = _projectState.ActiveProject;
        if (project == null) return new ArrangementSyncOutcome(ArrangementSyncSummary.Empty, CommandResult.NoChartLoaded());

        var sourceIndex = project.Arrangements.IndexOf(source);
        var targetIndex = project.Arrangements.IndexOf(target);
        if (sourceIndex < 0 || targetIndex < 0 || sourceIndex == targetIndex)
            return new ArrangementSyncOutcome(ArrangementSyncSummary.Empty, CommandResult.NothingToDo("Status_ArrangementSyncNoPair"));

        try
        {
            var arrangementIndex = _undo.GetActiveArrangementIndex();
            var levelIndex = _undo.GetActiveLevelIndex();
            var vocalTrackIndex = _undo.GetActiveVocalTrackIndex();
            var before = ChartSnapshotUndo.CloneProject(project);
            var after = ChartSnapshotUndo.CloneProject(project);

            var afterTarget = after.Arrangements[targetIndex];
            var targetLevelCount = afterTarget.Levels.Count;
            var summary = ArrangementSoundSync.Apply(after.Arrangements[sourceIndex], afterTarget, options);
            if (!summary.WouldChangeAnything)
                return new ArrangementSyncOutcome(summary, CommandResult.NothingToDo("Status_ArrangementSyncNothingToDo"));

            // The sync wrote into the HARDEST level; every easier level of a ladder is
            // derived from it and is now stale, so rebuild them from it (over a range only in
            // the phrases it touches). Without a generator result the stale levels stay as
            // they were, which is logged.
            if (targetLevelCount > 1 &&
                !PhraseLevelRebuild.TryRebuild(_levelGenerationService, afterTarget, targetLevelCount, after.Beats,
                    ArrangementFingeringStyle.OfSong(project, target), options?.Start, options?.End))
            {
                _logger.Warning(AppLogCategory.Editing,
                    $"Synced '{source.Name}' -> '{target.Name}', but its {targetLevelCount - 1} easier level(s) " +
                    "could not be regenerated and are now out of date with the hardest one.");
            }

            _historyService.Do(new ChartSnapshotUndo.ProjectSnapshotAction(_undo, before, after, arrangementIndex, levelIndex,
                vocalTrackIndex));
            // The target's old sounds were reconciled in place, but a selection
            // pointing at a hand shape or anchor that was REPLACED is dangling.
            _chartEditor.Selection.ClearAll();
            _chartEditor.RequestRedraw();
            _logger.Info(AppLogCategory.Editing,
                $"Synced '{source.Name}' -> '{target.Name}': {summary.SharedSounds} shared sound(s), " +
                $"{summary.SoundsChanged} changed, {summary.HandShapes} hand shape(s), " +
                $"{summary.Anchors} anchor(s), {summary.Templates} template(s) minted.");
            var applied = CommandResult.Done("Status_ArrangementSyncApplied", summary.SoundsChanged, summary.HandShapes, summary.Anchors, target.Name);
            return new ArrangementSyncOutcome(summary, applied with { Severity = StatusSeverity.Success });
        }
        catch (Exception ex)
        {
            _logger.Error(AppLogCategory.Editing, "Arrangement sync failed.", ex);
            return new ArrangementSyncOutcome(ArrangementSyncSummary.Empty, CommandResult.Failed("Status_ArrangementSyncFailed", ex.Message));
        }
    }
}
