// PowerToolMaintenance: the charting power tools - level generation, phrase-iteration propagation, the MIDI draft apply and refret.
using DotCharter.Localization;
using DotCharter.Services.Editing.Fingering;
using DotCharter.Services.Editing.Improvement;
using DotCharter.Services.Editing.Phrases;
using DotCharter.Services.Editing.Refret;
using DotCharter.Services.Parsing.Midi;
using DotCharter.Services.State;

namespace DotCharter.Services.Editing.Maintenance;

// The "charting power tools": auto difficulty-level generation, phrase-iteration
// propagation, the MIDI draft apply, and the refret engine.
//
// All tools record edits through IHistoryService. Level generation snapshots one
// arrangement; MIDI apply and refret snapshot the project. Phrase propagation
// records its own CompositeAction, so this layer only resolves the source and
// refreshes the view.
/// <summary>
///     Level generation's position: levels BUILT so far, out of the request.
/// </summary>
public readonly record struct LevelGenerationProgress(int CompletedLevels, int TotalLevels)
{
    /// <summary>0..1, clamped. 0 for an empty request rather than NaN.</summary>
    public double Fraction =>
        TotalLevels <= 0 ? 0.0 : Math.Clamp(CompletedLevels / (double)TotalLevels, 0.0, 1.0);
}

public interface IPowerToolMaintenance
{
    CommandResult GenerateLevels(int levelCount);

    /// <summary>
    ///     <see cref="GenerateLevels" /> with the one expensive phase on a worker
    ///     and a per-level report. The clone and the history node still land on
    ///     the UI thread — see the remarks on the implementation for why that
    ///     split is the safe one. Still ONE undo node.
    /// </summary>
    Task<CommandResult> GenerateLevelsAsync(int levelCount, IProgress<LevelGenerationProgress>? progress = null);

    /// <summary>Copies the phrase iteration under the playhead onto its siblings; a done result's first argument is how many.</summary>
    CommandResult PropagatePhraseAtPlayhead();

    CommandResult ApplyMidiDraft(MidiChartDraft draft, bool replaceBeatGrid);

    CommandResult Refret();
}

public sealed class PowerToolMaintenance : IPowerToolMaintenance
{
    private readonly IChartEditorSurface _chartEditor;
    private readonly IHistoryService _historyService;
    private readonly ILevelGenerationService _levelGenerationService;
    private readonly IAppLogger _logger;
    private readonly IPhraseIterationPropagationService _phrasePropagationService;
    private readonly ProjectState _projectState;
    private readonly IRefretService _refretService;
    private readonly ILocalizationService _localization;
    private readonly ChartSnapshotUndo _undo;

    public PowerToolMaintenance(
        IChartEditorSurface chartEditor,
        IHistoryService historyService,
        ILevelGenerationService levelGenerationService,
        IAppLogger logger,
        IPhraseIterationPropagationService phrasePropagationService,
        ProjectState projectState,
        IRefretService refretService,
        ILocalizationService localization)
    {
        _chartEditor = chartEditor;
        _historyService = historyService;
        _levelGenerationService = levelGenerationService;
        _logger = logger;
        _phrasePropagationService = phrasePropagationService;
        _projectState = projectState;
        _refretService = refretService;
        _localization = localization;
        _undo = new ChartSnapshotUndo(projectState, chartEditor, logger);
    }

    private string FormatPosition(FractionalPosition position)
        => position.FormatWithMs(_chartEditor.Beats);

    private string L(string key) => _localization[key];

    /// <summary>
    ///     Expands the active arrangement's hardest level into
    ///     <paramref name="levelCount" /> progressively thinner difficulty levels.
    ///     The inverse of <see cref="ChartGenerationMaintenance.SquashLevels" />; recorded as one undoable
    ///     project snapshot.
    /// </summary>
    public CommandResult GenerateLevels(int levelCount)
    {
        // offThread: false takes no await, so the task is already completed here
        // — this is a shape-sharing wrapper, not a sync-over-async block.
        var run = GenerateLevelsCoreAsync(levelCount, progress: null, offThread: false);
        return run.GetAwaiter().GetResult();
    }

    /// <inheritdoc cref="GenerateLevels" />
    public Task<CommandResult> GenerateLevelsAsync(int levelCount, IProgress<LevelGenerationProgress>? progress = null)
        => GenerateLevelsCoreAsync(levelCount, progress, offThread: true);

    /// <summary>
    ///     <para>
    ///         <b>What is safe to move off the UI thread, and what is not.</b>
    ///         Level generation does NOT mutate the live project while it works:
    ///         it takes two <c>ChartProjectCloner.CloneArrangement</c> snapshots, runs the
    ///         generator over the <c>after</c> CLONE, and publishes the result
    ///         through one <c>ArrangementSnapshotAction</c>, which reconciles
    ///         it into the live graph (<c>ChartProjectRestorer</c>).
    ///     </para>
    ///     <para>
    ///         So the PROLOGUE (both clones read the live graph) and the EPILOGUE
    ///         (the history node writes it) stay on the UI thread — exactly the
    ///         reason the save pipeline clones there. The middle phase is the only
    ///         one whose cost scales with the request (up to 20 levels × every
    ///         sound of the source level), owns nothing but the clone, and is
    ///         therefore the one that runs on a worker.
    ///     </para>
    ///     <para>
    ///         The dialog that drives this stays OPEN for the duration, which is
    ///         what makes the split safe rather than merely fast: its scrim blocks
    ///         the pointer and <c>GlobalChordGate</c> refuses every editing key
    ///         while <c>HasOpenDialog</c>, so nothing can edit the live project
    ///         between the clone and the apply and make <c>before</c> a lie.
    ///     </para>
    /// </summary>
    private async Task<CommandResult> GenerateLevelsCoreAsync(int levelCount,
        IProgress<LevelGenerationProgress>? progress, bool offThread)
    {
        var project = _projectState.ActiveProject;
        var arrangement = _projectState.ActiveArrangement;
        if (project == null || arrangement == null) return CommandResult.NothingToDo("Status_NoArrangementSelected");

        if (levelCount < 2) return CommandResult.NothingToDo("Status_GenerateLevelsNoChange");

        try
        {
            var arrangementIndex = _undo.GetActiveArrangementIndex();
            var vocalTrackIndex = _undo.GetActiveVocalTrackIndex();
            var live = ChartSnapshotUndo.LiveArrangementAt(project, arrangementIndex);
            if (live == null) return CommandResult.NothingToDo("Status_GenerateLevelsNoChange");

            // One arrangement changes, so the step snapshots one. The beats are copied:
            // the generator may run off the UI thread while the charter keeps editing.
            var before = ChartProjectCloner.CloneArrangement(live, retainIdentities: true);
            var target = ChartProjectCloner.CloneArrangement(live, retainIdentities: true);
            var map = new GeneratedLevelOwners(target);
            var templates = LevelTemplateOrphans.Capture(target);
            var beats = project.Beats.Select(b => b.Clone()).ToList();

            // Forwards SYNCHRONOUSLY. Marshalling is the caller's decision and
            // the caller already made it — the dialog hands in a Progress<T>
            // built on the UI thread. A second Progress<T> here would post a
            // post, and make the report order untestable.
            var levelProgress = progress == null ? null : new LevelProgressAdapter(progress, levelCount);
            var songStyle = ArrangementFingeringStyle.OfSong(project, live);

            // The beat grid is what tells the generator which sounds sit on a
            // measure downbeat — without it only on/off-beat importance survives.
            var generated = offThread
                ? await Task.Run(() =>
                    _levelGenerationService.TryGenerate(target, levelCount, beats, levelProgress, songStyle))
                : _levelGenerationService.TryGenerate(target, levelCount, beats, levelProgress, songStyle);

            if (!generated) return CommandResult.NothingToDo("Status_GenerateLevelsNoChange");

            if (!ReferenceEquals(project, _projectState.ActiveProject) ||
                !ReferenceEquals(arrangement, _projectState.ActiveArrangement) ||
                !ReferenceEquals(live, ChartSnapshotUndo.LiveArrangementAt(project, arrangementIndex)))
            {
                return CommandResult.Silent;
            }

            map.Apply(target);

            var previousLevelCount = arrangement.Levels.Count;

            // Land on the TOP level (index N-1) — that one is a verbatim clone of
            // the source chart, so the editor shows what the user just had. The reduced templates
            // the replaced levels played and the new ones do not go in the same node.
            var levels = _undo.LevelOperationAction(live, arrangementIndex, before, target, templates,
                levelCount - 1, vocalTrackIndex);
            _historyService.Do(new CompositeAction([levels]) { LinkPolicyOverride = LinkPolicy.ShareFirstChanged });

            // Reconciliation keeps the old level instance alive as a reduction. Select the
            // full chart for this command only; undo/redo still preserve surviving view state.
            if (ReferenceEquals(_projectState.ActiveArrangement, live))
                _projectState.ActiveLevel = ChartLevels.Hardest(live);

            _chartEditor.RequestRedraw();
            _logger.Info(AppLogCategory.Editing,
                $"Generated difficulty levels for arrangement '{target.Name}'. PreviousLevelCount={previousLevelCount}, NewLevelCount={levelCount}.");
            return CommandResult.Done("Status_GenerateLevelsApplied", levelCount, target.Name) with { Severity = StatusSeverity.Success };
        }
        catch (Exception ex)
        {
            _logger.Error(AppLogCategory.Editing, "Difficulty-level generation failed.", ex);
            return CommandResult.Failed("Status_GenerateLevelsFailed", ex.Message);
        }
    }

    /// <summary>Maps the generator's raw "levels built" counter onto the caller's
    /// report. See the construction site for why it does not marshal.</summary>
    private sealed class LevelProgressAdapter(IProgress<LevelGenerationProgress> inner, int total)
        : IProgress<int>
    {
        public void Report(int built) => inner.Report(new LevelGenerationProgress(built, total));
    }

    /// <summary>
    ///     "This chorus appears 4× — apply my edit to all of them": copies the
    ///     content of the phrase iteration under the playhead into every other
    ///     iteration of the same phrase. Returns the number of rewritten targets.
    /// </summary>
    public CommandResult PropagatePhraseAtPlayhead()
    {
        var arrangement = _projectState.ActiveArrangement;
        if (arrangement == null) return CommandResult.NothingToDo("Status_NoArrangementSelected");

        var ordered = PhraseMarkers.Iterations(arrangement).Iterations.OrderBy(pi => pi.Position).ToList();
        if (ordered.Count == 0) return CommandResult.NothingToDo("Status_PropagatePhraseNoIterations");

        // An iteration's span runs from its position to the next iteration's, so
        // the one that OWNS the playhead is the last iteration at or before it.
        // Before the first iteration, fall back to the first one.
        var playhead = TimelineMath.PositionFromMs(_projectState.CurrentTimeMs, _chartEditor.Beats);
        var source = ordered.LastOrDefault(pi => pi.Position <= playhead) ?? ordered[0];

        try
        {
            var count = _phrasePropagationService.PropagateToAllIterations(source);
            if (count == 0) return CommandResult.NothingToDo("Status_PropagatePhraseNoTargets");

            // The targets' old sounds were removed from the live collections —
            // any selection still pointing at them is dangling.
            _chartEditor.Selection.ClearAll();
            _chartEditor.RequestRedraw();
            _logger.Info(AppLogCategory.Editing,
                $"Propagated phrase iteration at {FormatPosition(source.Position)} (phrase {source.PhraseId}) to {count} other iteration(s) of arrangement '{arrangement.Name}'.");
            return CommandResult.Counted(CommandOutcome.Done, "Status_PropagatePhraseAppliedOne", "Status_PropagatePhraseApplied", count) with
            {
                Severity = StatusSeverity.Success
            };
        }
        catch (Exception ex)
        {
            _logger.Error(AppLogCategory.Editing, "Phrase-iteration propagation failed.", ex);
            return CommandResult.Failed("Status_PropagatePhraseFailed", ex.Message);
        }
    }

    /// <summary>
    ///     Accepts a parsed MIDI draft as a NEW arrangement ("draft layer") —
    ///     nothing existing is touched, so rejecting the import is deleting the
    ///     arrangement. Optionally replaces the project beat grid with the MIDI's
    ///     own tempo map (the draft's note positions are expressed on THAT grid).
    ///     One undoable project snapshot.
    /// </summary>
    public CommandResult ApplyMidiDraft(MidiChartDraft draft, bool replaceBeatGrid)
    {
        ArgumentNullException.ThrowIfNull(draft);

        var project = _projectState.ActiveProject;
        if (project == null) return CommandResult.NothingToDo("Status_MidiImportNoProject");

        if (draft.Notes.Count == 0) return CommandResult.NothingToDo("Status_MidiImportNothingFound");

        try
        {
            var previousArrangementIndex = _undo.GetActiveArrangementIndex();
            var previousLevelIndex = _undo.GetActiveLevelIndex();
            var vocalTrackIndex = _undo.GetActiveVocalTrackIndex();
            var before = ChartSnapshotUndo.CloneProject(project);
            var after = ChartSnapshotUndo.CloneProject(project);

            var template = previousArrangementIndex >= 0 && previousArrangementIndex < after.Arrangements.Count
                ? after.Arrangements[previousArrangementIndex]
                : after.Arrangements.FirstOrDefault();
            if (replaceBeatGrid && after.IsBeatMapLocked)
            {
                _logger.Info(AppLogCategory.Import,
                    "Beat map is locked — MIDI tempo-map replacement skipped; the draft arrangement still applies.");
            }

            var (draftArrangement, replaced) = MidiDraftImport.Apply(after, draft, template, L("MidiImport_DraftName"), replaceBeatGrid);
            replaceBeatGrid = replaced;

            // Undo must land back on the arrangement the user was editing, so the
            // action carries the PREVIOUS indices; the freshly imported draft is
            // selected below, on the live project the action just installed.
            _historyService.Do(new ChartSnapshotUndo.ProjectSnapshotAction(_undo, before, after, previousArrangementIndex,
                previousLevelIndex, vocalTrackIndex));

            var applied = _projectState.ActiveProject;
            if (applied != null && applied.Arrangements.Count > 0)
                _projectState.ActiveArrangement = applied.Arrangements[^1];

            _chartEditor.RequestRedraw();
            _logger.Info(AppLogCategory.Import,
                $"MIDI draft applied. Arrangement='{draftArrangement.Name}', notes={draft.Notes.Count}, replacedBeatGrid={replaceBeatGrid}, beats={after.Beats.Count}.");
            return CommandResult.Done("Status_MidiImportApplied", draftArrangement.Name, draft.Notes.Count);
        }
        catch (Exception ex)
        {
            _logger.Error(AppLogCategory.Import, "MIDI draft apply failed.", ex);
            return CommandResult.Failed("Status_MidiImportFailed", ex.Message);
        }
    }

    /// <summary>
    ///     The refret engine: re-assigns string/fret positions for the SAME
    ///     sounding pitches to minimize hand movement and stretch. Operates on
    ///     the selection's range when notes/chords are selected, else on the
    ///     whole active arrangement. One undoable project snapshot.
    /// </summary>
    public CommandResult Refret()
    {
        var project = _projectState.ActiveProject;
        var arrangement = _projectState.ActiveArrangement;
        if (project == null || arrangement == null) return CommandResult.NothingToDo("Status_NoArrangementSelected");

        try
        {
            var arrangementIndex = _undo.GetActiveArrangementIndex();
            var levelIndex = _undo.GetActiveLevelIndex();
            var vocalTrackIndex = _undo.GetActiveVocalTrackIndex();
            var range = FhpGenerationCommands.GetSelectedSoundRange(_chartEditor);
            var live = ChartSnapshotUndo.LiveArrangementAt(project, arrangementIndex);
            if (live == null) return CommandResult.NothingToDo("Status_NoArrangementSelected");

            var run = RefretRun.Execute(_refretService, project, live, levelIndex, range);
            var result = run.Result;

            if (!result.HasChanges) return CommandResult.NothingToDo("Status_RefretNoChange");

            _historyService.Do(new ChartSnapshotUndo.ArrangementSnapshotAction(_undo, arrangementIndex, run.Before, run.Target,
                levelIndex, vocalTrackIndex));

            _logger.Info(AppLogCategory.Editing, run.LogLine());
            return CommandResult.Counted(CommandOutcome.Done, "Status_RefretAppliedOne", "Status_RefretApplied", result.SoundsChanged,
                result.TravelImprovementPercent);
        }
        catch (Exception ex)
        {
            _logger.Error(AppLogCategory.Editing, "Refret failed.", ex);
            return CommandResult.Failed("Status_RefretFailed", ex.Message);
        }
    }
}
