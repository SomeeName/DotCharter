// ChordEditingMaintenance: chord editing - hand-shape templates, a vocal at the playhead, and the forwards to ChordConversionCommands.
using DotCharter.Services.Editing.ChordShapes;
using DotCharter.Services.Editing.Fixing;
using DotCharter.Services.State;

namespace DotCharter.Services.Editing.Maintenance;

// Chord-editing surface: hand-shape template application, vocal insertion at the playhead,
// and the forwards to ChordConversionCommands (notes to chords and back, flags, fingering).

public interface IChordEditingMaintenance
{
    CommandResult ApplyHandShapeTemplateToSelectedChords();

    CommandResult InsertVocalAtPlayhead();

    CommandResult ToggleSelectedChordSplit();

    CommandResult ToggleSelectedChordOnlyBox();

    CommandResult ToggleSelectedChordPassOtherNotes();

    CommandResult ConvertSelectedNotesToPowerChord(bool big);

    /// <summary>Switches every two-fret octave shape of the ACTIVE arrangement between <c>1·4</c> and <c>1·3</c> (<see cref="TwoFretPairFingering" />), ONE undo node.</summary>
    CommandResult ToggleTwoFretOctaveFingering();

    /// <summary>
    ///     The same for every two-string power chord (root + fifth on adjacent
    /// strings, the fifth two frets up): first press <c>1·4</c>, the
    ///     next back to <c>1·3</c>.
    /// </summary>
    CommandResult TogglePowerChordFingering();

    CommandResult MergeSelectedNotesIntoChords();

    /// <summary>"Muted strums → muted chord" on the selection (or the playhead's phrase): ONE undo node (<see cref="ChordShapes.MutedStrumChords" />).</summary>
    CommandResult ConvertMutedStrumsToChords();

    CommandResult SplitSelectedChordsIntoNotes();

    /// <summary>EOF's Ctrl+G, ghost gems: <see cref="ChordShapes.GhostGemCommands.Toggle" />.</summary>
    CommandResult ToggleGhostGems();

    /// <summary>The tapped-harmonic shortcut: <see cref="ChordShapes.GhostGemCommands.TappedHarmonic" />.</summary>
    CommandResult MakeTappedHarmonic();
}

public sealed class ChordEditingMaintenance : IChordEditingMaintenance
{
    private readonly IChordNamingPolicy _policy;
    private readonly IChartEditorSurface _chartEditor;
    private readonly IConfigurationService _configService;
    private readonly IHistoryService _historyService;
    private readonly IAppLogger _logger;
    private readonly ProjectState _projectState;
    private readonly ChartSnapshotUndo _undo;

    /// <summary>Notes to chords and back, chord flags, two-fret fingering and muted strums.</summary>
    private readonly ChordConversionCommands _chordConversion;

    public ChordEditingMaintenance(
        IChartEditorSurface chartEditor,
        IConfigurationService configService,
        IHistoryService historyService,
        IAppLogger logger,
        IChordNamingPolicy policy,
        ProjectState projectState)
    {
        _chartEditor = chartEditor;
        _configService = configService;
        _historyService = historyService;
        _logger = logger;
        _projectState = projectState;
        _undo = new ChartSnapshotUndo(projectState, chartEditor, logger);
        _policy = policy;
        _chordConversion = new ChordConversionCommands(projectState, chartEditor, historyService, logger, policy);
    }

    /// <summary>
    /// For each selected chord, finds the hand-shape that contains it and
    /// re-points the chord at that hand-shape's chord-template (rebuilding
    /// the chord's notes from the template fret pattern). Mirrors RsCharter's
    /// <c>SET_HAND_SHAPE_TEMPLATE_ON_CHORDS</c> action — useful when the user
    /// has reshaped a hand-shape and wants the chords inside it to follow.
    /// </summary>
    public CommandResult ApplyHandShapeTemplateToSelectedChords()
    {
        var arrangement = _projectState.ActiveArrangement;
        var level = _projectState.ActiveLevel;
        if (arrangement == null || level == null) return CommandResult.NothingToDo("Status_NoActiveLevel");

        var selectedChords = _chartEditor.SelectedChords.ToList();
        if (selectedChords.Count == 0) return CommandResult.NothingToDo("Status_ApplyHandShapeTemplate_NoChords");

        var (targets, newStates) = HandShapeTemplateTargets(arrangement, level, selectedChords);
        if (targets.Count == 0) return CommandResult.NothingToDo("Status_ApplyHandShapeTemplate_NoMatches");

        var action = new SwitchTemplateAction(targets, newStates,
            [], [], _chartEditor);
        if (!_historyService.Do(ChordShapes.StrandedShapes.Wrap(arrangement, action))) return CommandResult.Silent;

        _chartEditor.RequestRedraw();
        _logger.Info(AppLogCategory.Editing,
            $"Applied hand-shape template to {targets.Count} chord(s) on arrangement '{arrangement.Name}'.");
        return CommandResult.Counted(CommandOutcome.Done, "Status_ApplyHandShapeTemplate_DoneOne", "Status_ApplyHandShapeTemplate_Done", targets.Count);
    }

    /// <summary>
    ///     The chords of <paramref name="chords" /> the hand shape over them would re-point (the latest-starting shape that
    ///     covers each one), and each one as it becomes on that shape's template. Apply hand-shape template to chords
    ///     and its chart step both read this.
    /// </summary>
    internal static (List<Chord> Targets, List<Chord> NewStates) HandShapeTemplateTargets(
        Arrangement arrangement, ChartLevel level, IEnumerable<Chord> chords)
    {
        var targets = new List<Chord>();
        var newStates = new List<Chord>();
        foreach (var chord in chords)
        {
            // Containment is the ONE shared span rule HandShape.Covers: start inclusive, end EXCLUSIVE, so a chord on a
            // shape's end belongs to the next shape (or none), never to the one that ends there.
            HandShape? containing = null;
            foreach (var hs in level.HandShapes)
            {
                if (!hs.Covers(chord.Position)) continue;
                if (containing == null || hs.Position > containing.Position)
                    containing = hs;
            }

            if (containing == null || containing.TemplateId < 0) continue;
            var template = arrangement.FindChordTemplate(containing.TemplateId);
            if (template == null || chord.TemplateId == template.Id) continue;

            var newChord = chord.Clone();
            newChord.ApplyTemplate(template);
            targets.Add(chord);
            newStates.Add(newChord);
        }

        return (targets, newStates);
    }

    /// <summary>
    /// Inserts a placeholder lyric ("+") at the playhead in the active vocal track.
    /// Mirrors RsCharter's <c>INSERT_VOCAL</c> action — used for quick-blocking out
    /// vocal positions before dropping in the actual lyric text.
    /// </summary>
    public CommandResult InsertVocalAtPlayhead()
    {
        var project = _projectState.ActiveProject;
        if (project == null) return CommandResult.NothingToDo("Status_NoChartLoaded");
        var beats = project.Beats;
        if (beats.Count == 0) return CommandResult.NothingToDo("Status_TempoMapOperationNoChange");

        var track = _chartEditor.ActiveVocalTrack ?? project.VocalTracks.FirstOrDefault();
        if (track == null) return CommandResult.NothingToDo("Status_InsertVocal_NoTrack");

        var tapMs = _projectState.CurrentTimeMs;
        var startPos = TimelineMath.PositionFromMs(tapMs, beats);
        var endPos = TimelineMath.PositionFromMs(tapMs + 250.0, beats);

        _historyService.Do(VocalInsertion.Create(track, startPos, endPos));

        _chartEditor.RequestRedraw();
        _logger.Info(AppLogCategory.Editing, $"Inserted placeholder lyric at {tapMs:F0} ms in track '{track.Name}'.");
        return CommandResult.Done("Status_VocalInserted", $"{tapMs:0} ms");
    }

    public CommandResult ToggleSelectedChordSplit() => ToggleChordFlag(ChordFlag.SplitIntoNotes, "split-into-notes");

    public CommandResult ToggleSelectedChordOnlyBox() => ToggleChordFlag(ChordFlag.OnlyBox, "force-no-notes (only-box)");

    public CommandResult ToggleSelectedChordPassOtherNotes() => ToggleChordFlag(ChordFlag.PassOtherNotes, "pass-other-notes");

    public CommandResult ToggleTwoFretOctaveFingering() => _chordConversion.ToggleTwoFretOctaveFingering();

    public CommandResult TogglePowerChordFingering() => _chordConversion.TogglePowerChordFingering();

    public CommandResult ConvertMutedStrumsToChords() => _chordConversion.ConvertMutedStrumsToChords();

    public CommandResult ConvertSelectedNotesToPowerChord(bool big) => _chordConversion.ConvertSelectedNotesToPowerChord(big);

    public CommandResult MergeSelectedNotesIntoChords() => _chordConversion.MergeSelectedNotesIntoChords();

    public CommandResult SplitSelectedChordsIntoNotes() => _chordConversion.SplitSelectedChordsIntoNotes();

    private CommandResult ToggleChordFlag(ChordFlag flag, string label) => _chordConversion.ToggleChordFlag(flag, label);

    // the ghost-gem verbs live in their own collaborator (GhostGemCommands).
    public CommandResult ToggleGhostGems() =>
        ChordShapes.GhostGemCommands.Toggle(_policy, _projectState, _chartEditor, _historyService, _logger);

    public CommandResult MakeTappedHarmonic() =>
        ChordShapes.GhostGemCommands.TappedHarmonic(_projectState, _chartEditor, _historyService, _logger,
            _configService.LoadAppConfig().TappedHarmonicFretOffset);
}
