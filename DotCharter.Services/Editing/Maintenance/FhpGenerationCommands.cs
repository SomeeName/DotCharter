using DotCharter.Services.Editing.Fingering;
using DotCharter.Services.State;

namespace DotCharter.Services.Editing.Maintenance;

/// <summary>
/// Generate FHP, for the whole arrangement and for the selected range: the anchors the generator
///     proposes replace the ones in scope in ONE undo node, together with the fingering of every
///     chord that follows the hand (a free grip gets its own template minted in that node; a
///     shared template is never edited). A collaborator <see cref="ChartGenerationMaintenance" />
///     owns and forwards to.
/// </summary>
internal sealed class FhpGenerationCommands(
    ProjectState projectState,
    IChartEditorSurface chartEditor,
    IHistoryService historyService,
    IAppLogger logger,
    IFretAnchorGenerationService fretAnchorGenerationService)
{
    private readonly IChartEditorSurface _chartEditor = chartEditor;
    private readonly IFretAnchorGenerationService _fretAnchorGenerationService = fretAnchorGenerationService;
    private readonly IHistoryService _historyService = historyService;
    private readonly IAppLogger _logger = logger;
    private readonly ProjectState _projectState = projectState;

    public CommandResult GenerateFhp()
    {
        var arrangement = _projectState.ActiveArrangement;
        if (arrangement == null) return CommandResult.NothingToDo("Status_NoArrangementSelected");

        var plan = PlanArrangement(_projectState.ActiveProject?.Arrangements ?? [], arrangement, _fretAnchorGenerationService, _chartEditor);
        if (plan is null) return CommandResult.NothingToDo("Status_FhpNoFrettedNotes");

        var (action, generatedCount, replacedCount, chordRepoints, minted) = plan.Value;
        if (!_historyService.Do(action)) return CommandResult.Silent;

        SelectionBulkOps.ReplaceWith(_chartEditor.Selection.SelectedAnchors,
            _projectState.ActiveLevel?.Anchors ?? Enumerable.Empty<FretAnchor>());

        _chartEditor.RequestRedraw();
        _logger.Info(AppLogCategory.Editing,
            $"Generated FHP anchors for arrangement '{arrangement.Name}'. Levels={arrangement.Levels.Count}, anchors={generatedCount}, replaced={replacedCount}, " +
            $"chords re-fingered={chordRepoints}, templates minted={minted}.");
        return replacedCount > 0
            ? CommandResult.Done("Status_FhpRegenerated", generatedCount, replacedCount)
            : CommandResult.Done("Status_FhpGenerated", generatedCount);
    }

    /// <summary>
    ///     Generate FHP for a whole arrangement as ONE action that has not run, shared by the menu and the MCP
    ///     <c>generate-fhp</c> step: every level's anchors replaced by the generator's, the free grips that follow the hand
    ///     (minted in the same action, a shared template is never edited), and the counts the status line reports. Null when
    ///     no level has a fretted sound to place a hand on.
    /// </summary>
    internal static (CompositeAction Action, int Generated, int Replaced, int ChordRepoints, int Minted)? PlanArrangement(
        IReadOnlyList<Arrangement> song, Arrangement arrangement, IFretAnchorGenerationService generator, IChartEditorSurface? editor)
    {
        // Regenerate: existing anchors are replaced (one undoable action).
        // The tool does not refuse when anchors exist, which would make it dead on
        // every imported chart — imports always generate anchors.
        var actions = new List<IChartAction>();
        var generatedCount = 0;
        var replacedCount = 0;
        // A chord whose fingering is still the suggestion is FREE: the walk may
        // keep the hand where it is and the chord's fingering follows.
        // Its variant is its own template, minted in THIS undo node with the
        // anchors; the shared template is never touched.
        // A power chord or octave the arrangement has no majority for follows the
        // song's other arrangements.
        var freeGrip = ChordFingeringFollower.FreeGripResolver(arrangement, null,
            ArrangementFingeringStyle.HintsFromOthers(arrangement,
                ArrangementFingeringStyle.OfOtherArrangements(song, arrangement)));
        var fingering = new FingeringGenerationService();
        var minted = new List<ChordTemplate>();
        var chordRepoints = new List<(Chord, int, int)>();
        var shapeRepoints = new List<(HandShape, int, int)>();
        foreach (var level in arrangement.Levels)
        {
            var generatedAnchors = generator
                .GenerateAnchors(level, chordTemplates: arrangement.ChordTemplates, capo: arrangement.Capo,
                    bassArrangement: ArrangementInstrument.IsBassPart(arrangement), freeGrip: freeGrip,
                    tuning: arrangement)
                .ToList();
            if (generatedAnchors.Count == 0) continue;

            if (level.Anchors.Count > 0)
            {
                replacedCount += level.Anchors.Count;
                actions.Add(new RemoveAnchorsAction(level.Anchors, level.Anchors.ToList()));
            }

            actions.Add(new AddAnchorsAction(level.Anchors, generatedAnchors));
            generatedCount += generatedAnchors.Count;

            var plan = ChordFingeringFollower.Plan(arrangement, level, generatedAnchors, freeGrip, fingering, minted);
            minted.AddRange(plan.MintedTemplates);
            chordRepoints.AddRange(plan.Chords);
            shapeRepoints.AddRange(plan.HandShapes);
        }

        if (generatedCount == 0 || actions.Count == 0) return null;

        if (minted.Count > 0) actions.Insert(0, new AddChordTemplatesAction(arrangement.ChordTemplates, minted));
        if (chordRepoints.Count > 0) actions.Add(new SetTemplateIdsAction(chordRepoints, editor));
        if (shapeRepoints.Count > 0) actions.Add(new SetHandShapeTemplateIdsAction(shapeRepoints, editor));

        // A generator, not a gesture: the first linked copy it changed is written into every other copy.
        var action = new CompositeAction(actions) { LabelKey = "History_GenerateFhp", LinkPolicyOverride = LinkPolicy.ShareFirstChanged };
        return (action, generatedCount, replacedCount, chordRepoints.Count, minted.Count);
    }

    public CommandResult GenerateFhpForSelection()
    {
        var level = _projectState.ActiveLevel;
        if (level == null) return CommandResult.NothingToDo("Status_NoActiveLevel");

        var range = GetSelectedSoundRange(_chartEditor);
        if (range == null) return CommandResult.NothingToDo("Status_SelectNoteChordRange");

        var plan = PlanRange(_projectState.ActiveArrangement, level, range.Value.Start, range.Value.End, _fretAnchorGenerationService);
        if (plan is not var (action, generatedAnchors, removed)) return CommandResult.NothingToDo("Status_FhpNoFrettedNotesInRange");

        if (!_historyService.Do(action)) return CommandResult.Silent;

        SelectionBulkOps.ReplaceWith(_chartEditor.Selection.SelectedAnchors, generatedAnchors);

        _chartEditor.RequestRedraw();
        _logger.Info(AppLogCategory.Editing,
            $"Generated FHP anchors for selected range. Start={FormatPosition(range.Value.Start)}, End={FormatPosition(range.Value.End)}, removed={removed}, added={generatedAnchors.Count}.");
        return CommandResult.Done("Status_FhpGeneratedForRange", generatedAnchors.Count);
    }

    /// <summary>
    ///     Generate FHP for a range of one level as ONE action that has not run, shared by the menu's selection verb and
    ///     the MCP <c>generate-fhp-range</c> step: the anchors from <paramref name="start" /> to <paramref name="end" />
    ///     (both included) replaced by the generator's. Null when the range has no fretted sound to place a hand on.
    /// </summary>
    internal static (CompositeAction Action, IReadOnlyList<FretAnchor> Generated, int Replaced)? PlanRange(Arrangement? arrangement,
        ChartLevel level, FractionalPosition start, FractionalPosition end, IFretAnchorGenerationService generator)
    {
        var generatedAnchors = generator
            .GenerateAnchors(level, start, end, arrangement?.ChordTemplates, arrangement?.Capo ?? 0,
                arrangement is { } active && ArrangementInstrument.IsBassPart(active), tuning: arrangement)
            .ToList();
        if (generatedAnchors.Count == 0) return null;

        var anchorsToReplace = level.Anchors.Where(anchor => anchor.Position >= start && anchor.Position <= end).ToList();
        var actions = new List<IChartAction>();
        if (anchorsToReplace.Count > 0)
            actions.Add(new RemoveAnchorsAction(level.Anchors, anchorsToReplace));
        actions.Add(new AddAnchorsAction(level.Anchors, generatedAnchors));

        // A generator, not a gesture: the first linked copy it changed is written into every other copy.
        var action = new CompositeAction(actions) { LabelKey = "History_GenerateFhp", LinkPolicyOverride = LinkPolicy.ShareFirstChanged };
        return (action, generatedAnchors, anchorsToReplace.Count);
    }

    /// <summary>The span from the first selected note or chord to the last one's end, or null with nothing selected.</summary>
    public static (FractionalPosition Start, FractionalPosition End)? GetSelectedSoundRange(IChartEditorSurface editor)
    {
        var selectedNotes = editor.SelectedNotes.ToList();
        var selectedChords = editor.SelectedChords.ToList();
        if (selectedNotes.Count == 0 && selectedChords.Count == 0) return null;

        var start = FractionalPosition.Min(
            selectedNotes.Count > 0 ? selectedNotes.Min(n => n.Position) : new FractionalPosition(999999),
            selectedChords.Count > 0 ? selectedChords.Min(c => c.Position) : new FractionalPosition(999999));

        var end = FractionalPosition.Max(
            selectedNotes.Count > 0 ? selectedNotes.Max(n => n.EndPosition) : FractionalPosition.Zero,
            selectedChords.Count > 0 ? selectedChords.Max(c => c.EndPosition) : FractionalPosition.Zero);

        if (end < start) end = start;
        return (start, end);
    }

    private string FormatPosition(FractionalPosition position)
        => position.FormatWithMs(_chartEditor.Beats);
}
