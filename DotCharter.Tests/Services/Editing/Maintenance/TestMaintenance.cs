// TestMaintenance: the six maintenance services behind one interface, for tests only; production takes the one it needs.
using DotCharter.Services.Editing.FretAnchors;
using DotCharter.Services.Editing.ChordShapes;
using DotCharter.Services.Editing.Fixing;
using DotCharter.Services.Editing.Phrases;
using DotCharter.Services.Editing.Refret;
using DotCharter.Services.Editing.Sync;
using DotCharter.Services.Import.Audio;
using DotCharter.Services.Parsing.Midi;
using DotCharter.Services.Session;
using DotCharter.Localization;

namespace DotCharter.Services.Editing.Maintenance;

/// <summary>All six chart maintenance services behind one interface (tests only).</summary>
public interface ITestMaintenance : ITempoMapMaintenance, IChartGenerationMaintenance, IPowerToolMaintenance,
    IExportFixMaintenance, IChordEditingMaintenance, IStructureMaintenance;

/// <summary>Forwards every verb to the feature service that owns it.</summary>
public sealed class TestMaintenance(
    ITempoMapMaintenance tempoMap,
    IChartGenerationMaintenance generation,
    IPowerToolMaintenance powerTools,
    IExportFixMaintenance exportFixes,
    IChordEditingMaintenance chordEditing,
    IStructureMaintenance structure) : ITestMaintenance
{
    public CommandResult FixChart(FixChartGroups groups) => generation.FixChart(groups);

    public Task<FixChartPreview> PreviewFixChartAsync(FixChartGroups groups) => generation.PreviewFixChartAsync(groups);

    public CommandResult RemoveDoubleStopChordNames() => generation.RemoveDoubleStopChordNames();

    public bool RunAsSingleUndoStep(Action mutate) => generation.RunAsSingleUndoStep(mutate);

    public CommandResult DeleteActiveArrangement() => generation.DeleteActiveArrangement();

    public CommandResult DeleteActiveVocalTrack() => generation.DeleteActiveVocalTrack();

    public CommandResult AutoFixChart() => generation.AutoFixChart();

    public CommandResult SquashLevels() => generation.SquashLevels();

    public CommandResult ApplyDlcBuilderFixes(IReadOnlyList<Arrangement>? arrangements = null) => exportFixes.ApplyDlcBuilderFixes(arrangements);

    public int FixExportFinding(Export.Validation.ExportFixKind kind, Arrangement arrangement) => exportFixes.FixExportFinding(kind, arrangement);

    public Tones.ToneKeyRepairProposal? RepairUndefinedToneKey(string undefinedKey) => exportFixes.RepairUndefinedToneKey(undefinedKey);

    public int GenerateShowlights() => exportFixes.GenerateShowlights();

    public int TrimMetadataSpaces() => exportFixes.TrimMetadataSpaces();

    public int AssignDlcKey(string key) => exportFixes.AssignDlcKey(key);

    public int CreateMissingToneDefinitions(Arrangement arrangement) => exportFixes.CreateMissingToneDefinitions(arrangement);

    public CommandResult GenerateLevels(int levelCount) => powerTools.GenerateLevels(levelCount);

    public Task<CommandResult> GenerateLevelsAsync(int levelCount, IProgress<LevelGenerationProgress>? progress = null) => powerTools.GenerateLevelsAsync(levelCount, progress);

    public CommandResult PropagatePhraseAtPlayhead() => powerTools.PropagatePhraseAtPlayhead();

    public CommandResult CopyStructureToOtherArrangements(bool fitToTarget = false) => structure.CopyStructureToOtherArrangements(fitToTarget);

    public ArrangementSyncOutcome SyncArrangement(Arrangement source, Arrangement target, ArrangementSyncOptions? options = null) => structure.SyncArrangement(source, target, options);

    public CommandResult ApplyMidiDraft(MidiChartDraft draft, bool replaceBeatGrid) => powerTools.ApplyMidiDraft(draft, replaceBeatGrid);

    public CommandResult Refret() => powerTools.Refret();

    public CommandResult GenerateFhp() => generation.GenerateFhp();

    public CommandResult GenerateFhpForSelection() => generation.GenerateFhpForSelection();

    public CommandResult GenerateHandShapesForArrangement() => generation.GenerateHandShapesForArrangement();

    public CommandResult ApplyHandShapeTemplateToSelectedChords() => chordEditing.ApplyHandShapeTemplateToSelectedChords();

    public CommandResult SetDefaultStartSilence(double seconds) => tempoMap.SetDefaultStartSilence(seconds);

    public Task<CommandResult> AddSilenceAtBeginningAsync(double seconds) => tempoMap.AddSilenceAtBeginningAsync(seconds);

    public Task<CommandResult> AddSilenceAtEndAsync(double seconds) => tempoMap.AddSilenceAtEndAsync(seconds);

    public Task<CommandResult> PutFirstBeatAtAsync(double seconds) => tempoMap.PutFirstBeatAtAsync(seconds);

    public CommandResult AddMeasuresAtStart(int measureCount) => tempoMap.AddMeasuresAtStart(measureCount);

    public CommandResult AddMeasuresAtEnd(int measureCount) => tempoMap.AddMeasuresAtEnd(measureCount);

    public CommandResult InsertBeatAtPlayhead() => tempoMap.InsertBeatAtPlayhead();

    public CommandResult RemoveBeatAtPlayhead() => tempoMap.RemoveBeatAtPlayhead();

    public CommandResult AnchorEveryMeasure() => tempoMap.AnchorEveryMeasure();

    public CommandResult RemoveAllAnchors() => tempoMap.RemoveAllAnchors();

    public CommandResult InsertMeasuresAtPlayhead(int measureCount, MeasureInsertTempo? tempo = null) => tempoMap.InsertMeasuresAtPlayhead(measureCount, tempo);

    public MeasureInsertTempo? PlayheadBarTempo() => tempoMap.PlayheadBarTempo();

    public CommandResult AlignBeatGridToNotes(double offsetMs) => tempoMap.AlignBeatGridToNotes(offsetMs);

    public CommandResult MoveBeatGrid(double offsetMs) => tempoMap.MoveBeatGrid(offsetMs);

    public CommandResult ToggleBeatMapLock() => tempoMap.ToggleBeatMapLock();

    public CommandResult InsertVocalAtPlayhead() => chordEditing.InsertVocalAtPlayhead();

    public CommandResult ToggleSelectedChordSplit() => chordEditing.ToggleSelectedChordSplit();

    public CommandResult ToggleSelectedChordOnlyBox() => chordEditing.ToggleSelectedChordOnlyBox();

    public CommandResult ToggleSelectedChordPassOtherNotes() => chordEditing.ToggleSelectedChordPassOtherNotes();

    public CommandResult ConvertSelectedNotesToPowerChord(bool big) => chordEditing.ConvertSelectedNotesToPowerChord(big);

    public CommandResult ToggleTwoFretOctaveFingering() => chordEditing.ToggleTwoFretOctaveFingering();

    public CommandResult TogglePowerChordFingering() => chordEditing.TogglePowerChordFingering();

    public CommandResult MergeSelectedNotesIntoChords() => chordEditing.MergeSelectedNotesIntoChords();

    public CommandResult ConvertMutedStrumsToChords() => chordEditing.ConvertMutedStrumsToChords();

    public CommandResult SplitSelectedChordsIntoNotes() => chordEditing.SplitSelectedChordsIntoNotes();

    public CommandResult ToggleGhostGems() => chordEditing.ToggleGhostGems();

    public CommandResult MakeTappedHarmonic() => chordEditing.MakeTappedHarmonic();

    /// <summary>The pending audio reload of the last Add silence (tests wait on it).</summary>
    internal Task SilenceAudioSettled => tempoMap is TempoMapMaintenance t ? t.SilenceAudioSettled : Task.CompletedTask;

    /// <summary>The six services built by hand, for tests that wire the chart tools without a container.</summary>
    public static TestMaintenance Create(
        IConfigurationService configService,
        IChartImprovementService chartImprovementService,
        ILevelSquashService levelSquashService,
        ILevelGenerationService levelGenerationService,
        IPhraseIterationPropagationService phrasePropagationService,
        IFretAnchorGenerationService fretAnchorGenerationService,
        IProjectSessionService projectSession,
        IHistoryService historyService,
        IAppLogger logger,
        ProjectState projectState,
        IChartEditorSurface chartEditor,
        IArrangementAutoFixService autoFixService,
        IRefretService refretService,
        ILocalizationService localization,
        IChordNamingPolicy policy,
        IAudioSilenceSplicer? silenceSplicer = null) =>
        new(
            new TempoMapMaintenance(chartEditor, configService, historyService, logger, projectSession, projectState, localization, silenceSplicer),
            new ChartGenerationMaintenance(chartEditor, chartImprovementService, configService, fretAnchorGenerationService, historyService, levelSquashService, logger, policy, projectState, autoFixService),
            new PowerToolMaintenance(chartEditor, historyService, levelGenerationService, logger, phrasePropagationService, projectState, refretService, localization),
            new ExportFixMaintenance(chartEditor, configService, fretAnchorGenerationService, historyService, logger, projectState, autoFixService, localization),
            new ChordEditingMaintenance(chartEditor, configService, historyService, logger, policy, projectState),
            new StructureMaintenance(chartEditor, configService, historyService, levelGenerationService, logger, projectState, policy));
}
