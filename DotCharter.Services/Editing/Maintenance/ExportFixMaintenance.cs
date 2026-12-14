// ExportFixMaintenance: "Apply DLC Builder fixes" and the export findings' Fix — each run
// is ONE project-snapshot undo node — and the undefined-tone-key repair.
using DotCharter.Localization;
using DotCharter.Services.Editing.Fixing;
using DotCharter.Services.Editing.Preparation;
using DotCharter.Services.Editing.Tones;
using DotCharter.Services.Export.DynamicDifficulty;
using DotCharter.Services.Export.Validation;
using DotCharter.Services.Export;
using DotCharter.Services.State;

namespace DotCharter.Services.Editing.Maintenance;

public interface IExportFixMaintenance
{
    /// <summary>
    /// "Apply DLC Builder fixes": what every Rocksmith export runs on its copy (DLC Builder's fixes, then
    ///     dynamic difficulty for a one-level arrangement) on <paramref name="arrangements" /> (default: the
    ///     active one) IN the project, as ONE undo node. How many it changed.
    /// </summary>
    CommandResult ApplyDlcBuilderFixes(IReadOnlyList<Arrangement>? arrangements = null);

    /// <summary>Runs the chart verb that repairs an export finding on <paramref name="arrangement" />
    /// as ONE undo node; the number of changes. A tone fix is the Tone designer, not a chart edit.</summary>
    int FixExportFinding(Export.Validation.ExportFixKind kind, Arrangement arrangement);

    /// <summary>Applies <see cref="Tones.ToneKeyRepair" />'s rename for <paramref name="undefinedKey" /> as ONE
    /// undo node. Null, and nothing changed, when the project leaves the repair in doubt.</summary>
    Tones.ToneKeyRepairProposal? RepairUndefinedToneKey(string undefinedKey);

    /// <summary>Export fix: stores the generated show lights (one undo node); the count added.</summary>
    int GenerateShowlights();

    /// <summary>Export fix: trims and de-doubles the spaces in the song title, artist and album (one undo node); 1 when something changed.</summary>
    int TrimMetadataSpaces();

    /// <summary>Export fix: sets the song's DLC key (one undo node); 1 when it changed.</summary>
    int AssignDlcKey(string key);

    /// <summary>Export fix: defines the tone names <paramref name="arrangement" /> lacks (one undo node); the count.</summary>
    int CreateMissingToneDefinitions(Arrangement arrangement);
}

public sealed class ExportFixMaintenance : IExportFixMaintenance
{
    private readonly IChartEditorSurface _chartEditor;
    private readonly IConfigurationService _configService;
    private readonly IFretAnchorGenerationService _fretAnchorGenerationService;
    private readonly IHistoryService _historyService;
    private readonly IAppLogger _logger;
    private readonly ProjectState _projectState;
    private readonly IArrangementAutoFixService _autoFixService;
    private readonly ILocalizationService _localization;
    private readonly ChartSnapshotUndo _undo;
    private readonly ExportQuickFixCommands _exportQuickFixes;

    public ExportFixMaintenance(
        IChartEditorSurface chartEditor,
        IConfigurationService configService,
        IFretAnchorGenerationService fretAnchorGenerationService,
        IHistoryService historyService,
        IAppLogger logger,
        ProjectState projectState,
        IArrangementAutoFixService autoFixService,
        ILocalizationService localization)
    {
        _chartEditor = chartEditor;
        _configService = configService;
        _fretAnchorGenerationService = fretAnchorGenerationService;
        _historyService = historyService;
        _logger = logger;
        _projectState = projectState;
        _autoFixService = autoFixService;
        _localization = localization;
        _undo = new ChartSnapshotUndo(projectState, chartEditor, logger);
        _exportQuickFixes = new ExportQuickFixCommands(projectState, chartEditor, historyService, localization, logger);
    }

    private string L(string key) => _localization[key];

    private string L(string key, params object[] args) => _localization.Format(key, args);

    private ExportFindingFixer Fixer() => new(_autoFixService, _fretAnchorGenerationService);

    /// <inheritdoc />
    public CommandResult ApplyDlcBuilderFixes(IReadOnlyList<Arrangement>? arrangements = null)
    {
        var project = _projectState.ActiveProject;
        if (project == null) return CommandResult.NoChartLoaded();

        var wanted = arrangements ?? (_projectState.ActiveArrangement is { } active ? [active] : []);
        var indices = wanted.Select(a => project.Arrangements.IndexOf(a))
            .Where(i => i >= 0 && project.Arrangements[i].ArrangementType != ArrangementType.Vocal)
            .Distinct()
            .ToList();
        if (indices.Count == 0) return CommandResult.NothingToDo("Status_NoArrangementSelected");

        var shownWasSingleLevel = _projectState.ActiveArrangement is { Levels.Count: 1 } current &&
                                  indices.Contains(project.Arrangements.IndexOf(current));
        try
        {
            // The same steps the export runs, whatever the export toggles say: this verb is asked for.
            var config = _configService.LoadAppConfig();
            var steps = DlcBuilderSteps.FromConfig(config) with { ApplyFixes = true };
            var audioLength = _projectState.TotalAudioLengthMs > 0 ? _projectState.TotalAudioLengthMs : (double?)null;
            var changed = RunOnSnapshot(project, after => ApplyDlcBuilderFixes(after, indices, steps, audioLength), c => c);

            // Freshly generated levels land on the TOP one, which is the chart the charter just had.
            if (shownWasSingleLevel && _projectState.ActiveArrangement is { Levels.Count: > 1 } shown)
            {
                _projectState.ActiveLevel = ChartLevels.Hardest(shown);
            }

            _logger.Info(AppLogCategory.Editing,
                $"Applied DLC Builder's fixes and dynamic difficulty to {changed} of {indices.Count} arrangement(s) ({steps.LevelCountMode} level counts).");
            var result = changed > 0
                ? CommandResult.Counted(CommandOutcome.Done, "Status_DlcBuilderFixesAppliedOne", "Status_DlcBuilderFixesApplied", changed)
                : CommandResult.NothingToDo("Status_DlcBuilderFixesNoChange");
            return result with { Severity = StatusSeverity.Success };
        }
        catch (Exception ex) when (ex is InvalidOperationException or InvalidDataException or ArgumentException
                                       or IndexOutOfRangeException or KeyNotFoundException or FormatException
                                       or NullReferenceException)
        {
            _logger.Error(AppLogCategory.Editing, "Applying DLC Builder's fixes failed.", ex);
            return CommandResult.Failed("Status_DlcBuilderFixesFailed", ex.Message);
        }
    }

    /// <summary>
    ///     "Apply DLC Builder fixes" on <paramref name="after" />, a copy of the project, for the arrangements at
    ///     <paramref name="indices" />: the structure the export generates for a chart without one, then DLC Builder's
    ///     build steps. The menu and the MCP <c>dlc-builder-fixes</c> step both run this. The number of arrangements changed.
    /// </summary>
    internal static int ApplyDlcBuilderFixes(ChartProject after, IReadOnlyList<int> indices, DlcBuilderSteps steps, double? audioLength)
    {
        var count = 0;
        foreach (var i in indices)
        {
            PhraseSectionGenerator.GenerateIfAbsent(after.Arrangements[i], after.Beats, audioLength ?? 0);
            if (DlcBuilderBuildSteps.Apply(after, after.Arrangements[i], audioLength, steps) is not { } built) continue;
            after.Arrangements[i] = built;
            count++;
        }

        return count;
    }

    /// <inheritdoc />
    public int FixExportFinding(ExportFixKind kind, Arrangement arrangement)
    {
        var project = _projectState.ActiveProject;
        var index = project?.Arrangements.IndexOf(arrangement) ?? -1;
        if (project == null || index < 0 || kind is ExportFixKind.None or ExportFixKind.OpenToneDesigner) return 0;

        try
        {
            var changes = RunOnSnapshot(project, after => Fixer().Fix(kind, after, after.Arrangements[index]), c => c);
            _projectState.SetMessage(changes > 0
                ? _localization.Plural("Status_ExportFixAppliedOne", "Status_ExportFixApplied", changes, arrangement.Name)
                : L("Status_ExportFixNoChange", arrangement.Name), changes > 0 ? StatusSeverity.Success : StatusSeverity.Warning);
            _logger.Info(AppLogCategory.Editing, $"Export fix {kind} on '{arrangement.Name}': {changes} change(s).");
            return changes;
        }
        catch (Exception ex)
        {
            _logger.Error(AppLogCategory.Editing, $"Export fix {kind} failed.", ex);
            _projectState.SetMessage(L("Status_ExportFixFailed", ex.Message), StatusSeverity.Error);
            return 0;
        }
    }

    public int GenerateShowlights() => _exportQuickFixes.GenerateShowlights();
    public int TrimMetadataSpaces() => _exportQuickFixes.TrimMetadataSpaces();
    public int AssignDlcKey(string key) => _exportQuickFixes.AssignDlcKey(key);
    public int CreateMissingToneDefinitions(Arrangement arrangement) => _exportQuickFixes.CreateMissingToneDefinitions(arrangement);

    /// <inheritdoc />
    public ToneKeyRepairProposal? RepairUndefinedToneKey(string undefinedKey)
    {
        var project = _projectState.ActiveProject;
        if (project == null || ToneKeyRepair.ProposeFor(project, undefinedKey) is not { } repair) return null;

        _historyService.Do(repair.Action);
        _chartEditor.RequestRedraw();
        _projectState.SetMessage(L("Status_ToneKeyRepaired", repair.From, repair.To), StatusSeverity.Success);
        _logger.Info(AppLogCategory.Editing, $"Export fix: renamed tone '{repair.From}' to '{repair.To}', the undefined key the chart uses.");
        return repair;
    }

    /// <summary>Clones the live project, runs <paramref name="work" /> on the clone and, when it
    /// changed anything, records the before/after pair as ONE undo node.</summary>
    private T RunOnSnapshot<T>(ChartProject project, Func<ChartProject, T> work, Func<T, int> changes)
    {
        var arrangementIndex = _undo.GetActiveArrangementIndex();
        var levelIndex = _undo.GetActiveLevelIndex();
        var vocalTrackIndex = _undo.GetActiveVocalTrackIndex();
        var before = ChartSnapshotUndo.CloneProject(project);
        var after = ChartSnapshotUndo.CloneProject(project);
        var result = work(after);
        if (changes(result) > 0)
        {
            _historyService.Do(new ChartSnapshotUndo.ProjectSnapshotAction(_undo, before, after, arrangementIndex, levelIndex,
                vocalTrackIndex));
            _chartEditor.RequestRedraw();
        }

        return result;
    }
}
