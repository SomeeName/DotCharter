// ChartGenerationMaintenance: whole-chart generation and repair - auto-fix, improve, the FHP forwards, hand shapes, level squash, arrangement/vocal delete and the single-undo-step runner.
using DotCharter.Services.Editing.ChordShapes;
using DotCharter.Services.Editing.Fingering;
using DotCharter.Services.Editing.Fixing;
using DotCharter.Services.Editing.HandShapes;
using DotCharter.Services.Editing.Improvement;
using DotCharter.Services.State;

namespace DotCharter.Services.Editing.Maintenance;

// Whole-chart generation and repair surface: FHP anchor generation,
// the auto-fix pipeline (Improve chart runs through FixChart), and level squashing.

public interface IChartGenerationMaintenance
{
    /// <summary>
    ///     "Fix chart…": runs the checked groups (<see cref="FixChartGroups.Errors" /> = Auto-fix arrangements,
    ///     <see cref="FixChartGroups.Polish" /> = Improve chart) on the live chart as ONE undo step.
    /// </summary>
    CommandResult FixChart(FixChartGroups groups);

    /// <summary>What <see cref="FixChart" /> would change, counted per kind, from a run on a copy; the project is not touched.</summary>
    Task<FixChartPreview> PreviewFixChartAsync(FixChartGroups groups);

    CommandResult RemoveDoubleStopChordNames();

    /// <summary>
    ///     Runs <paramref name="mutate" /> against the LIVE project and commits
    ///     whatever it changed as ONE undo node.
    ///     <para>
    ///         For bulk operations that already write straight into the project
    ///         graph through other services — the tab importers above all —
    ///         restructuring them to mutate a clone would be a large and risky
    ///         change, while snapshotting AROUND them is exact: the before/after
    ///         pair captures everything, whatever they touched.
    ///     </para>
    ///     <para>
    ///         Returns false when there is no project. Exceptions from
    ///         <paramref name="mutate" /> propagate — the caller reports its own
    ///         failure — but no history node is pushed for a run that threw.
    ///     </para>
    /// </summary>
    bool RunAsSingleUndoStep(Action mutate);

    /// <summary>Deletes the active arrangement as one undo node. Refuses to delete the last one.</summary>
    CommandResult DeleteActiveArrangement();

    /// <summary>Deletes the active vocal track as one undo node.</summary>
    CommandResult DeleteActiveVocalTrack();

    CommandResult AutoFixChart();

    CommandResult SquashLevels();

    CommandResult GenerateFhp();

    CommandResult GenerateFhpForSelection();

    /// <summary>Covers every chord no hand shape covers, on every level of the active arrangement: one undo step.</summary>
    CommandResult GenerateHandShapesForArrangement();
}

public sealed class ChartGenerationMaintenance : IChartGenerationMaintenance
{
    private readonly IChartEditorSurface _chartEditor;
    private readonly IChartImprovementService _chartImprovementService;
    private readonly IConfigurationService _configService;
    private readonly IHistoryService _historyService;
    private readonly ILevelSquashService _levelSquashService;
    private readonly IAppLogger _logger;
    private readonly IChordNamingPolicy _policy;
    private readonly ProjectState _projectState;
    private readonly IArrangementAutoFixService _autoFixService;
    private readonly ChartSnapshotUndo _undo;

    /// <summary>Generate FHP for the arrangement and for the selection.</summary>
    private readonly FhpGenerationCommands _fhpGeneration;

    public ChartGenerationMaintenance(
        IChartEditorSurface chartEditor,
        IChartImprovementService chartImprovementService,
        IConfigurationService configService,
        IFretAnchorGenerationService fretAnchorGenerationService,
        IHistoryService historyService,
        ILevelSquashService levelSquashService,
        IAppLogger logger,
        IChordNamingPolicy policy,
        ProjectState projectState,
        IArrangementAutoFixService autoFixService)
    {
        _chartEditor = chartEditor;
        _chartImprovementService = chartImprovementService;
        _configService = configService;
        _historyService = historyService;
        _levelSquashService = levelSquashService;
        _logger = logger;
        _policy = policy;
        _projectState = projectState;
        _autoFixService = autoFixService;
        _undo = new ChartSnapshotUndo(projectState, chartEditor, logger);
        _fhpGeneration = new FhpGenerationCommands(projectState, chartEditor, historyService, logger,
            fretAnchorGenerationService);
    }

    /// <summary>The Issues tab's fixes for Fix chart's Errors group, checked with the app's rules and settings.</summary>
    private FindingFixPass FindingFixes() =>
        new(new ArrangementValidationService(_logger, ArrangementValidationService.DefaultRules(_configService), _configService), _policy);

    /// <summary>The Errors group of <see cref="FixChart" />: the Log Charter-parity auto-fix pipeline over every arrangement, one undo step.</summary>
    public CommandResult AutoFixChart() => FixChart(FixChartGroups.Errors);

    /// <summary>
    ///     What <see cref="FixChart" /> would change: the two operations run on a snapshot of the chart and the
    ///     counts are read off their results. The copy is taken on the calling thread, the work on a worker.
    /// </summary>
    public Task<FixChartPreview> PreviewFixChartAsync(FixChartGroups groups)
    {
        if (_projectState.ActiveProject is not { } project) return Task.FromResult(FixChartPreview.Empty);
        var copy = ChartSnapshotUndo.CloneProject(project);
        var config = _configService.LoadAppConfig();
        var audioLengthMs = _projectState.TotalAudioLengthMs;
        var runner = new FixChartRunner(_autoFixService, _chartImprovementService, FindingFixes());
        return Task.Run(() => runner.Run(copy, groups, config, audioLengthMs));
    }

    /// <summary>Runs the checked groups, Errors then Polish, on the live chart as ONE undo step.</summary>
    public CommandResult FixChart(FixChartGroups groups)
    {
        if (_projectState.ActiveProject is not { } project) return CommandResult.NoChartLoaded();

        if (groups == FixChartGroups.None) return CommandResult.Silent;
        try
        {
            var before = ChartSnapshotUndo.CloneProject(project);
            var after = ChartSnapshotUndo.CloneProject(project);
            var result = new FixChartRunner(_autoFixService, _chartImprovementService, FindingFixes())
                .Run(after, groups, _configService.LoadAppConfig(), _projectState.TotalAudioLengthMs);
            if (result.Total > 0)
            {
                _historyService.Do(new ChartSnapshotUndo.ProjectSnapshotAction(_undo, before, after, _undo.GetActiveArrangementIndex(),
                    _undo.GetActiveLevelIndex(), _undo.GetActiveVocalTrackIndex()));
            }

            _logger.Info(AppLogCategory.Editing, $"Fix chart {groups}: errors={result.ErrorCount}, polish={result.PolishCount}.");
            return result.ToResult(groups);
        }
        catch (Exception ex)
        {
            _logger.Error(AppLogCategory.Editing, "Fix chart failed.", ex);
            return CommandResult.Failed("Status_FixChartFailed", ex.Message);
        }
    }

    /// <summary>
    ///     Clears the chord name from every two-string shape in the project, as one
    ///     undoable snapshot.
    ///     <para>
    ///         The suppression setting only governs what the automatic namer mints
    ///         NEXT; a chart imported from a psarc carries the original charter's
    ///         names, and a chart authored before the setting existed carries its
    ///         own. This is how those get cleaned up, and it is why the setting
    ///         ships with a tool rather than on its own.
    ///     </para>
    /// </summary>
    public CommandResult RemoveDoubleStopChordNames()
    {
        var project = _projectState.ActiveProject;
        if (project == null) return CommandResult.NoChartLoaded();

        try
        {
            var config = _configService.LoadAppConfig();
            // The tool is an explicit request, so it runs even when the automatic
            // suppression is switched off -- the user just asked for it. Only the
            // power-chord exemption is read from the settings, because that says
            // WHICH shapes count, not whether to act.
            var options = new DoubleStopNameOptions(
                Suppress: true, KeepPowerChordNames: config.KeepPowerChordNames);

            var arrangementIndex = _undo.GetActiveArrangementIndex();
            var levelIndex = _undo.GetActiveLevelIndex();
            var vocalTrackIndex = _undo.GetActiveVocalTrackIndex();
            var before = ChartSnapshotUndo.CloneProject(project);
            var after = ChartSnapshotUndo.CloneProject(project);

            var cleared = DoubleStopChordNames.Strip(after, options);
            if (cleared > 0)
            {
                _historyService.Do(new ChartSnapshotUndo.ProjectSnapshotAction(_undo, before, after, arrangementIndex, levelIndex,
                    vocalTrackIndex));
            }

            _logger.Info(AppLogCategory.Editing,
                $"Double-stop chord names: cleared {cleared} template name(s) " +
                $"(power chords {(options.KeepPowerChordNames ? "kept" : "included")}).");
            return cleared > 0
                ? CommandResult.Counted(CommandOutcome.Done, "Status_DoubleStopNamesClearedOne", "Status_DoubleStopNamesCleared", cleared)
                : CommandResult.NothingToDo("Status_DoubleStopNamesNone");
        }
        catch (Exception ex)
        {
            _logger.Error(AppLogCategory.Editing, "Removing double-stop chord names failed.", ex);
            return CommandResult.Failed("Status_DoubleStopNamesFailed", ex.Message);
        }
    }

    public CommandResult GenerateFhp() => _fhpGeneration.GenerateFhp();

    public CommandResult GenerateFhpForSelection() => _fhpGeneration.GenerateFhpForSelection();

    public CommandResult SquashLevels()
    {
        var project = _projectState.ActiveProject;
        var arrangement = _projectState.ActiveArrangement;
        if (project == null || arrangement == null) return CommandResult.NothingToDo("Status_NoArrangementSelected");

        if (arrangement.Levels.Count <= 1) return CommandResult.NothingToDo("Status_SquashLevelsNoChange");

        try
        {
            var arrangementIndex = _undo.GetActiveArrangementIndex();
            var levelIndex = 0;
            var vocalTrackIndex = _undo.GetActiveVocalTrackIndex();
            var live = ChartSnapshotUndo.LiveArrangementAt(project, arrangementIndex);
            if (live == null) return CommandResult.NothingToDo("Status_SquashLevelsNoChange");

            // One arrangement changes, so the step snapshots one.
            var before = ChartProjectCloner.CloneArrangement(live, retainIdentities: true);
            var targetArrangement = ChartProjectCloner.CloneArrangement(live, retainIdentities: true);
            var templates = LevelTemplateOrphans.Capture(targetArrangement);
            if (!_levelSquashService.TrySquash(targetArrangement)) return CommandResult.NothingToDo("Status_SquashLevelsNoChange");

            // The reduced templates the dropped levels played go in the same node.
            _historyService.Do(_undo.LevelOperationAction(live, arrangementIndex, before, targetArrangement, templates,
                levelIndex, vocalTrackIndex));
            _logger.Info(AppLogCategory.Editing,
                $"Squashed levels for arrangement '{targetArrangement.Name}'. PreviousLevelCount={arrangement.Levels.Count}, NewLevelCount=1.");
            return CommandResult.Done("Status_SquashLevelsApplied", targetArrangement.Name) with { Severity = StatusSeverity.Success };
        }
        catch (Exception ex)
        {
            _logger.Error(AppLogCategory.Editing, "Squash levels failed.", ex);
            return CommandResult.Failed("Status_SquashLevelsFailed", ex.Message);
        }
    }

    /// <inheritdoc />
    public bool RunAsSingleUndoStep(Action mutate)
    {
        ArgumentNullException.ThrowIfNull(mutate);

        // No project: nothing to run. The only caller (the tab importers) needs an open chart to get here.
        var project = _projectState.ActiveProject;
        if (project == null) return false;

        var arrangementIndex = _undo.GetActiveArrangementIndex();
        var levelIndex = _undo.GetActiveLevelIndex();
        var vocalTrackIndex = _undo.GetActiveVocalTrackIndex();
        var before = ChartSnapshotUndo.CloneProject(project);

        var viewState = new MutationViewState(_projectState, _chartEditor);

        // Roll back partial imports before propagating the caller's failure.
        try
        {
            mutate();
        }
        catch
        {
            _projectState.ActiveProject = project;
            _undo.RestoreProjectSnapshot(before, arrangementIndex, levelIndex, vocalTrackIndex);
            viewState.Restore();
            throw;
        }

        var after = ChartSnapshotUndo.CloneProject(_projectState.ActiveProject ?? project);

        // Execute restores `after`, which the live project already equals.
        _historyService.Do(new ChartSnapshotUndo.ProjectSnapshotAction(_undo, before, after, arrangementIndex, levelIndex, vocalTrackIndex));
        return true;
    }

    /// <summary>
    ///     Deletes the active arrangement as ONE undo node.
    ///     <para>
    ///         <b>This must stay recoverable.</b> Removing the
    ///         arrangement straight out of the collection with no
    ///         <see cref="IHistoryService" /> involvement would mean Ctrl+Z could not
    ///         bring it back and hours of charting would go with it — the single most
    ///         destructive thing in the app, reachable from one menu click. The
    ///         same holds for the vocal track.
    ///     </para>
    ///     <para>
    ///         It goes through the project SNAPSHOT rather than a
    ///         remove-and-reinsert action because an arrangement is not just a row
    ///         in a list: undoing has to restore its levels, templates, phrases and
    ///         the selection state that pointed into it, which is exactly what
    ///         <c>ChartProjectCloner</c> already captures for save and recovery.
    ///     </para>
    /// </summary>
    /// <summary>
    ///     Delete arrangement's edit on <paramref name="after" />, a copy of the project: the arrangement at
    ///     <paramref name="index" /> goes. False, and nothing removed, for the last arrangement, which is always kept.
    ///     Shared by the menu and the MCP's delete-arrangement step.
    /// </summary>
    public static bool RemoveArrangement(ChartProject after, int index)
    {
        ArgumentNullException.ThrowIfNull(after);
        if (after.Arrangements.Count <= 1 || index < 0 || index >= after.Arrangements.Count) return false;
        after.Arrangements.RemoveAt(index);
        return true;
    }

    public CommandResult DeleteActiveArrangement()
    {
        var project = _projectState.ActiveProject;
        if (project == null) return CommandResult.NoChartLoaded();

        // A chart with no arrangement at all is not a state the editor can
        // represent, so the last one is kept.
        if (project.Arrangements.Count <= 1)
        {
            _logger.Warning(AppLogCategory.Project,
                "Delete arrangement requested but the project only has one arrangement.");
            return CommandResult.NothingToDo("Status_CannotDeleteLastArrangement");
        }

        try
        {
            var arrangementIndex = _undo.GetActiveArrangementIndex();
            if (arrangementIndex < 0) return CommandResult.Silent;

            var name = project.Arrangements[arrangementIndex].Name;
            var before = ChartSnapshotUndo.CloneProject(project);
            var after = ChartSnapshotUndo.CloneProject(project);
            RemoveArrangement(after, arrangementIndex);

            // Select a surviving arrangement: the one that shuffled into this
            // slot, or the last if the tail was deleted.
            var survivor = Math.Min(arrangementIndex, after.Arrangements.Count - 1);

            _historyService.Do(new ChartSnapshotUndo.ProjectSnapshotAction(_undo, before, after, survivor, 0, _undo.GetActiveVocalTrackIndex()));

            _logger.Info(AppLogCategory.Project,
                $"Deleted arrangement '{name}'. Remaining={after.Arrangements.Count}. Undoable.");
            return CommandResult.Done("Status_ArrangementDeleted", name);
        }
        catch (Exception ex)
        {
            _logger.Error(AppLogCategory.Project, "Delete arrangement failed.", ex);
            return CommandResult.Failed("Status_ArrangementDeleteFailed", ex.Message);
        }
    }

    /// <summary>
    ///     Deletes the active vocal track as ONE undo node. Same rationale as
    ///     <see cref="DeleteActiveArrangement" /> — and this is the one the owner
    ///     actually lost lyrics to.
    ///     <para>
    ///         Unlike an arrangement, a project with NO vocal track is a legitimate
    ///         state (most charts have none), so there is no last-one guard.
    ///     </para>
    /// </summary>
    public CommandResult DeleteActiveVocalTrack()
    {
        var project = _projectState.ActiveProject;
        if (project == null) return CommandResult.NoChartLoaded();

        try
        {
            var vocalTrackIndex = _undo.GetActiveVocalTrackIndex();
            if (vocalTrackIndex < 0 || vocalTrackIndex >= project.VocalTracks.Count) return CommandResult.Silent;

            var name = project.VocalTracks[vocalTrackIndex].Name;
            var before = ChartSnapshotUndo.CloneProject(project);
            var after = ChartSnapshotUndo.CloneProject(project);
            after.VocalTracks.RemoveAt(vocalTrackIndex);

            var survivor = Math.Min(vocalTrackIndex, after.VocalTracks.Count - 1);

            _historyService.Do(new ChartSnapshotUndo.ProjectSnapshotAction(_undo, before, after, _undo.GetActiveArrangementIndex(), _undo.GetActiveLevelIndex(), survivor));

            _logger.Info(AppLogCategory.Project,
                $"Deleted vocal track '{name}'. Remaining={after.VocalTracks.Count}. Undoable.");
            return CommandResult.Done("Status_VocalTrackDeleted", name);
        }
        catch (Exception ex)
        {
            _logger.Error(AppLogCategory.Project, "Delete vocal track failed.", ex);
            return CommandResult.Failed("Status_VocalTrackDeleteFailed", ex.Message);
        }
    }

    /// <summary>
    /// Tools ▸ Hand shapes ▸ Generate hand shapes (arrangement): covers every
    ///     chord no hand shape covers yet, on EVERY difficulty level of the active
    ///     arrangement, with the import path's grouping (<see cref="ChordHandShapePlanner" />).
    ///     It never touches a bar that exists, and the bars, the templates they mint and
    ///     the sentinel chords' repoints are ONE undo step.
    /// </summary>
    public CommandResult GenerateHandShapesForArrangement()
    {
        var arrangement = _projectState.ActiveArrangement;
        if (arrangement == null) return CommandResult.NothingToDo("Status_NoArrangementSelected");

        var plan = ArrangementHandShapeGenerator.Plan(_policy, arrangement,
            ArrangementFingeringStyle.OfSong(_projectState.ActiveProject, arrangement));
        if (plan.IsEmpty) return CommandResult.NothingToDo("Status_HandShapesAllChordsCovered");

        var actions = ArrangementHandShapeGenerator.BuildActions(_policy, arrangement, plan);
        if (!_historyService.Do(new CompositeAction(actions) { LabelKey = "History_GenerateHandShapes", LinkPolicyOverride = LinkPolicy.ShareFirstChanged }))
            return CommandResult.Silent;

        _chartEditor.RequestRedraw();
        _logger.Info(AppLogCategory.Editing,
            $"Generated hand shapes for arrangement '{arrangement.Name}'. Levels={plan.Levels.Count}, " +
            $"shapes={plan.HandShapeCount}, chords covered={plan.ChordCount}, templates minted={plan.MintedTemplates.Count}.");
        return CommandResult.Counted(CommandOutcome.Done, "Status_HandShapesGeneratedOne", "Status_HandShapesGenerated", plan.HandShapeCount,
            plan.ChordCount);
    }
}
