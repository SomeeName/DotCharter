using DotCharter.Services.Editing.ChordShapes;
using DotCharter.Services.Editing.Fingering;
using DotCharter.Services.Editing.Fixing;
using DotCharter.Services.State;

namespace DotCharter.Services.Editing.Maintenance;

/// <summary>
/// The verbs that turn notes into chords and back, set a chord's flags or fingering, and convert
///     muted strums: each reads the selection, plans, commits ONE undo node through the history
///     and says what happened. A collaborator <see cref="ChordEditingMaintenance" /> owns and
///     forwards to; it holds none of that class's snapshot machinery.
/// </summary>
internal sealed class ChordConversionCommands(
    ProjectState projectState,
    IChartEditorSurface chartEditor,
    IHistoryService historyService,
    IAppLogger logger,
    IChordNamingPolicy policy)
{
    private readonly IChartEditorSurface _chartEditor = chartEditor;
    private readonly IHistoryService _historyService = historyService;
    private readonly IAppLogger _logger = logger;
    private readonly ProjectState _projectState = projectState;

    public CommandResult ToggleTwoFretOctaveFingering() => ToggleTwoFretPairFingering(TwoFretPair.TwoFretOctave,
        new PairFingeringKeys("Status_OctaveFingeringNone", "Status_OctaveFingeringAlready",
            "Status_OctaveFingeringSetOne", "Status_OctaveFingeringSet", "History_OctaveFingering"));

    public CommandResult TogglePowerChordFingering() => ToggleTwoFretPairFingering(TwoFretPair.PowerChord,
        new PairFingeringKeys("Status_PowerChordFingeringNone", "Status_PowerChordFingeringAlready",
            "Status_PowerChordFingeringSetOne", "Status_PowerChordFingeringSet", "History_PowerChordFingering"));

    // every target template of the pair in the active arrangement,
    // edited in place (no fret moves, the index stays on the root) in ONE undo
    // node.
    private CommandResult ToggleTwoFretPairFingering(TwoFretPair pair, PairFingeringKeys keys)
    {
        var arrangement = _projectState.ActiveArrangement;
        if (arrangement == null) return CommandResult.NothingToDo("Status_NoArrangementSelected");

        // TwoFretPairFingering.Plan is the step's planner too, so both write the same edit.
        if (TwoFretPairFingering.Plan(arrangement, pair, null, _chartEditor) is not { } plan) return CommandResult.NothingToDo(keys.None);

        var actions = plan.Actions;
        var changedIds = plan.ChangedTemplateIds;
        var label = plan.Fingering == PairFingering.IndexRing ? "1·3" : "1·4";
        if (actions.Count == 0) return CommandResult.NothingToDo(keys.Already, label);

        if (!_historyService.Do(new CompositeAction(actions) { LabelKey = keys.History })) return CommandResult.Silent;

        // Count the chords the user hears about, on every level: a template is
        // arrangement-wide, so the fingering changed for all of them.
        var chords = arrangement.Levels.Sum(level => level.Chords.Count(c => changedIds.Contains(c.TemplateId)));
        _logger.Info(AppLogCategory.Editing,
            $"{pair} fingering set to {label} on {actions.Count} template(s), {chords} chord(s), arrangement '{arrangement.Name}'.");
        return CommandResult.Counted(CommandOutcome.Done, keys.SetOne, keys.Set, chords, label);
    }

    // muted single-note strums after a chord become fret-hand-muted copies of
    // it inside its hand shape (MutedStrumChords), as ONE undo node. The selection's
    // notes, or with nothing selected every note of the phrase under the playhead.
    public CommandResult ConvertMutedStrumsToChords()
    {
        var arrangement = _projectState.ActiveArrangement;
        var level = _projectState.ActiveLevel;
        if (arrangement == null || level == null) return CommandResult.NothingToDo("Status_NoActiveLevel");

        var selectedNotes = _chartEditor.SelectedNotes.Where(level.Notes.Contains).ToHashSet();
        var selected = selectedNotes.Select(n => n.Position)
            .Concat(_chartEditor.SelectedChords.Where(level.Chords.Contains).Select(c => c.Position))
            .ToList();
        HashSet<GuitarNote> candidates;
        Func<FractionalPosition, bool> inSpan;
        string scope;
        if (selected.Count > 0)
        {
            var first = selected.Min();
            var last = selected.Max();
            candidates = selectedNotes;
            inSpan = p => p.CompareTo(first) >= 0 && p.CompareTo(last) <= 0;
            scope = "selection";
        }
        else
        {
            var (start, end) = PhraseSpanAtPlayhead(arrangement);
            inSpan = p => (start is not { } s || p.CompareTo(s) >= 0) && (end is not { } e || p.CompareTo(e) < 0);
            candidates = level.Notes.Where(n => inSpan(n.Position)).ToHashSet();
            scope = start is { } at ? $"phrase at {FormatPosition(at)}" : "level";
        }

        var plan = ChordShapes.MutedStrumChords.Plan(policy, arrangement, level, candidates, inSpan,
            ArrangementFingeringStyle.OfSong(_projectState.ActiveProject, arrangement));
        if (plan.Action is not { } action) return CommandResult.NothingToDo("Status_MutedStrums_None");

        if (!_historyService.Do(action)) return CommandResult.Silent;

        // The converted notes left the level; a selection still pointing at them dangles.
        _chartEditor.Selection.ClearAll();
        _chartEditor.RequestRedraw();
        _logger.Info(AppLogCategory.Editing,
            $"Muted strums to chord ({scope}): {plan.Converted} strum(s) converted, {plan.MintedTemplates} template(s) minted, " +
            $"{plan.HandShapesExtended} hand shape(s) extended, {plan.HandShapesAdded} added, arrangement '{arrangement.Name}'.");
        return CommandResult.Counted(CommandOutcome.Done, "Status_MutedStrums_ConvertedOne", "Status_MutedStrums_Converted", plan.Converted);
    }

    /// <summary>The span of the phrase iteration under the playhead (the last one at or before it, else
    /// the first), end exclusive; both null when neither phrase store has markers.</summary>
    private (FractionalPosition? Start, FractionalPosition? End) PhraseSpanAtPlayhead(Arrangement arrangement)
    {
        var ordered = PhraseMarkers.Iterations(arrangement).Iterations.OrderBy(pi => pi.Position).ToList();
        if (ordered.Count == 0) return (null, null);
        var playhead = TimelineMath.PositionFromMs(_projectState.CurrentTimeMs, _chartEditor.Beats);
        var index = Math.Max(0, ordered.FindLastIndex(pi => pi.Position <= playhead));
        return (ordered[index].Position, index + 1 < ordered.Count ? ordered[index + 1].Position : null);
    }

    public CommandResult ConvertSelectedNotesToPowerChord(bool big)
    {
        var arrangement = _projectState.ActiveArrangement;
        var level = _projectState.ActiveLevel;
        if (arrangement == null || level == null) return CommandResult.NothingToDo("Status_NoActiveLevel");

        var plan = ChordConversions.PowerChords(policy, arrangement, level, _chartEditor.SelectedNotes, big,
            ArrangementFingeringStyle.OfSong(_projectState.ActiveProject, arrangement));
        if (plan is null) return CommandResult.NothingToDo("Status_PowerChord_NoCandidates");

        if (!_historyService.Do(plan.Action)) return CommandResult.Silent;

        var newChords = plan.NewChords;
        SelectConvertedChords(level, newChords);
        _chartEditor.RequestRedraw();
        _logger.Info(AppLogCategory.Editing,
            $"Converted {newChords.Count} note(s) to {(big ? "big" : "small")} power chord(s).");
        return big
            ? CommandResult.Counted(CommandOutcome.Done, "Status_PowerChordBigCreatedOne", "Status_PowerChordBigCreated", newChords.Count)
            : CommandResult.Counted(CommandOutcome.Done, "Status_PowerChordSmallCreatedOne", "Status_PowerChordSmallCreated", newChords.Count);
    }

    /// <summary>
    ///     Merges the selected single notes into chords (<see cref="ChordConversions.MergeIntoChords" />): notes sharing
    ///     one position (two or more, distinct strings) become one chord, its template find-or-create through
    ///     <see cref="ChordTemplateResolver" />. One undoable action; notes that don't form a chord stay untouched.
    /// </summary>
    public CommandResult MergeSelectedNotesIntoChords()
    {
        var arrangement = _projectState.ActiveArrangement;
        var level = _projectState.ActiveLevel;
        if (arrangement == null || level == null) return CommandResult.NothingToDo("Status_NoActiveLevel");

        var plan = ChordConversions.MergeIntoChords(policy, arrangement, level, _chartEditor.SelectedNotes,
            ArrangementFingeringStyle.OfSong(_projectState.ActiveProject, arrangement));
        if (plan is null) return CommandResult.NothingToDo("Status_MergeChord_NoCandidates");

        if (!_historyService.Do(plan.Action)) return CommandResult.Silent;

        var newChords = plan.NewChords;
        SelectConvertedChords(level, newChords);
        _chartEditor.RequestRedraw();
        _logger.Info(AppLogCategory.Editing,
            $"Merged {plan.NotesRemoved} note(s) into {newChords.Count} chord(s) ({plan.NewTemplates} new template(s)).");
        return CommandResult.CountedWith(CommandOutcome.Done, "Status_NotesMergedIntoChordsOne", "Status_NotesMergedIntoChords", newChords.Count,
            plan.NotesRemoved, newChords.Count);
    }

    /// <summary>
    ///     The inverse of <see cref="MergeSelectedNotesIntoChords"/>: each
    ///     selected chord is replaced by its constituent notes (techniques,
    ///     sustains and bends carried over). Hand shapes are left in place —
    ///     they are independent authored elements. One undoable action.
    /// </summary>
    public CommandResult SplitSelectedChordsIntoNotes()
    {
        var level = _projectState.ActiveLevel;
        if (level == null) return CommandResult.NothingToDo("Status_NoActiveLevel");

        if (ChordConversions.SplitIntoNotes(level, _chartEditor.SelectedChords) is not { } plan) return CommandResult.NothingToDo("Status_NoChordsSelected");

        if (!_historyService.Do(plan.Action)) return CommandResult.Silent;

        _chartEditor.RequestRedraw();
        _logger.Info(AppLogCategory.Editing,
            $"Split {plan.Chords} chord(s) into {plan.Notes} note(s).");
        return CommandResult.Counted(CommandOutcome.Done, "Status_ChordsSplitIntoNotesOne", "Status_ChordsSplitIntoNotes", plan.Chords,
            plan.Notes);
    }

    public CommandResult ToggleChordFlag(ChordFlag flag, string label)
    {
        var level = _projectState.ActiveLevel;
        if (level == null) return CommandResult.NothingToDo("Status_NoActiveLevel");
        var selected = _chartEditor.SelectedChords.ToList();
        if (selected.Count == 0) return CommandResult.NothingToDo("Status_NoChordsSelected");

        // ChordFlags.Plan is the step's planner too, so both write the same edit.
        var action = ChordFlags.Plan(level, selected, flag, on: null);
        if (action is null || !_historyService.Do(action)) return CommandResult.Silent;
        _chartEditor.RequestRedraw();
        _logger.Info(AppLogCategory.Editing, $"Toggled {label} on {selected.Count} chord(s).");
        return CommandResult.Silent;
    }

    private void SelectConvertedChords(ChartLevel level, IEnumerable<Chord> converted)
    {
        var liveNotes = level.Notes.ToHashSet();
        var liveChords = level.Chords.ToHashSet();
        SelectionBulkOps.ReplaceWith(_chartEditor.Selection.SelectedNotes,
            _chartEditor.SelectedNotes.Where(liveNotes.Contains).ToList());
        SelectionBulkOps.ReplaceWith(_chartEditor.Selection.SelectedChords,
            _chartEditor.SelectedChords.Where(liveChords.Contains).Concat(converted).Distinct().ToList());
    }

    private string FormatPosition(FractionalPosition position)
        => position.FormatWithMs(_chartEditor.Beats);

    private sealed record PairFingeringKeys(string None, string Already, string SetOne, string Set, string History);
}
