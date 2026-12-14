// The chart editing and maintenance commands the menus, keybinds and the command
// palette invoke: clipboard, selection, snapping, zoom and hand shapes. The chord
// verbs are ChordTools and the tempo map's beat verbs are TempoMap.
using CommunityToolkit.Mvvm.Input;
using DotCharter.Presentation.Contracts.Dialogs;
using DotCharter.Presentation.Screens.Dialogs;
using DotCharter.Services.Editing.Maintenance;
using DotCharter.Services.Editing.Structure;
using DotCharter.UI.Constants;
using DotCharter.UI.Input;
using DotCharter.UI.ViewModels.Editor;

namespace DotCharter.UI.ViewModels.Shell;

/// <summary>The services the edit commands forward to.</summary>
public sealed record EditorCommandServices(
    ChartMaintenanceSet ChartMaintenance,
    IStructureGenerationService StructureGeneration,
    IGlobalEditingCoordinator GlobalEditing,
    IEventEditingService EventEditing,
    ILocalizationService Localization,
    IAppLogger Logger);

/// <summary>
///     The editor surfaces the edit commands read: the chart, the transport's grid, the clipboard's other-app
///     door and the project menu's Fit copied structure choice.
/// </summary>
public sealed record EditorCommandSurfaces(
    ProjectState ProjectState,
    ChartEditorViewModel ChartEditor,
    TransportViewModel Transport,
    ShellDialogsViewModel ShellDialogs,
    ImportMenuViewModel Imports,
    ProjectMenuViewModel Project);

/// <summary>
///     The Edit and Tools menus' chart verbs, their keybinds and their palette entries: one-line forwards to the
///     editing services, on the active arrangement and the current selection.
/// </summary>
/// <param name="services">The editing services.</param>
/// <param name="surfaces">The editor surfaces.</param>
/// <param name="adjustSelectionLength">Lengthens (+) or shortens (−) the selection by grid steps; true when it changed.</param>
public sealed partial class EditorCommands(
    EditorCommandServices services,
    EditorCommandSurfaces surfaces,
    Func<int, bool> adjustSelectionLength)
{
    private readonly ChartMaintenanceSet _chartMaintenance = services.ChartMaintenance;
    private readonly IGlobalEditingCoordinator _globalEditing = services.GlobalEditing;
    private readonly IEventEditingService _eventEditing = services.EventEditing;
    private readonly ILocalizationService _localization = services.Localization;
    private readonly ProjectState _projectState = surfaces.ProjectState;
    private readonly ChartEditorViewModel _chartEditor = surfaces.ChartEditor;
    private readonly TransportViewModel _transport = surfaces.Transport;

    /// <summary>
    /// Tools and the chart's context menu ▸ Apply DLC Builder fixes: DLC Builder's fixes, then dynamic
    ///     difficulty for a single-level arrangement, on the active arrangement as ONE undo step —
    ///     what every Rocksmith export already does to its copy, put into the project.
    /// </summary>
    [RelayCommand]
    private void ApplyDlcBuilderFixes() => _projectState.Show(_chartMaintenance.ExportFixes.ApplyDlcBuilderFixes(), _localization);

    [RelayCommand]
    private void RemoveDoubleStopChordNames() => _projectState.Show(_chartMaintenance.Generation.RemoveDoubleStopChordNames(), _localization);

    [RelayCommand]
    private void SquashLevels() => _projectState.Show(_chartMaintenance.Generation.SquashLevels(), _localization);

    /// <summary>
    ///     "This chorus appears 4× — apply my edit to all of them": replays the
    ///     content of the phrase iteration under the playhead into every other
    ///     iteration of the same phrase. Undoable as one action.
    /// </summary>
    [RelayCommand]
    private void PropagatePhrase() => _projectState.Show(_chartMaintenance.PowerTools.PropagatePhraseAtPlayhead(), _localization);

    /// <summary>
    ///     Fills in the structure a chart can be CERTAIN of: the COUNT and END
    ///     phrases (89 of 89 hand-finished arrangements in TestData/EOF carry
    ///     exactly one of each) and a <c>noguitar</c> section over every bracketed
    ///     silence (171 of 171 such sections in the corpus contain no sound at
    ///     all). One undoable step.
    ///     <para>
    ///         It never invents a section BOUNDARY — not one of the 24 GuitarPro
    ///         sources in the corpus carries a section marker, and only 14.8% of
    ///         sections follow a rest, so where a verse becomes a chorus has no
    ///         signal to derive it from and stays the charter's call.
    ///     </para>
    /// </summary>
    [RelayCommand]
    private void GenerateStructure()
    {
        var result = services.StructureGeneration.Generate();
        _projectState.MainDisplayMessage = result.IsEmpty
            ? _localization["Status_StructureNoChange"]
            : _localization.Format("Status_StructureGenerated",
                result.NoGuitarSections, result.CountPhrases + result.EndPhrases);
    }

    /// <summary>
    ///     The refret engine: re-assigns string/fret positions for the same
    ///     sounding pitches to minimize hand movement and stretch. Works on the
    ///     selection when notes are selected, else on the whole active
    ///     arrangement. Undoable as one action.
    /// </summary>
    [RelayCommand]
    private void Refret() => _projectState.Show(_chartMaintenance.PowerTools.Refret(), _localization);

    [RelayCommand]
    private void GenerateHandShape() => _globalEditing.GenerateHandShapeFromSelection();

    /// <summary>Tools ▸ Generate ▸ Arpeggio from selection: the
    /// same bars as Generate hand shape, each on an arpeggio template.</summary>
    [RelayCommand]
    private void GenerateArpeggio() => _globalEditing.GenerateArpeggioFromSelection();

    /// <summary>Tools ▸ Generate ▸ Hand shapes (arrangement): a bar
    /// over every chord no bar covers, on every level, one undo step.</summary>
    [RelayCommand]
    private void GenerateHandShapesForArrangement() => _projectState.Show(_chartMaintenance.Generation.GenerateHandShapesForArrangement(), _localization);

    /// <summary>Tools ▸ Generate ▸ Accept suggested hand shapes in selection: every
    /// dashed bar holding a selected sound becomes a plain bar, one undo step.</summary>
    [RelayCommand]
    private void AcceptSuggestedHandShapes() => _projectState.Show(_globalEditing.AcceptSuggestedHandShapesInSelection(arpeggio: false), _localization);

    /// <summary>…the same, each bar on an arpeggio template.</summary>
    [RelayCommand]
    private void AcceptSuggestedArpeggios() => _projectState.Show(_globalEditing.AcceptSuggestedHandShapesInSelection(arpeggio: true), _localization);

    /// <summary>Splits the hand shape covering each selected sound AT that
    /// sound — the charting fix for a bar drawn across a fret change.</summary>
    [RelayCommand]
    private void SplitHandShape() => _globalEditing.SplitHandShapeAtSelection();

    [RelayCommand]
    private void GripsFromHeldNotes()
    {
        _projectState.Show(_globalEditing.GripsFromHeldNotes(), _localization);
        _chartEditor.RequestRedraw();
    }

    [RelayCommand]
    private void HandShapesFromLetRing() => _projectState.Show(_globalEditing.HandShapesFromLetRing(), _localization);

    /// <summary>
    ///     Drops the last section placed this session again at the playhead, without a dialog; says on the status line
    ///     why when there is none yet or the marker there already is that section (<see cref="SectionStampKey" />).
    ///     One implementation behind the keybind and the command palette.
    /// </summary>
    [RelayCommand]
    private void StampSection()
    {
        if (SectionStampKey.Stamp(_eventEditing, _chartEditor.SnapToGrid(_projectState.CurrentTimeMs), _projectState, _localization))
            _chartEditor.RequestRedraw();
    }

    /// <summary>EOF's Place RS Section: the Place section dialog for the bar line nearest the playhead.</summary>
    [RelayCommand]
    private void PlaceSection() => surfaces.ShellDialogs.PlaceMarkerAtPlayhead(PlaceMarkerKind.Section);

    /// <summary>EOF's Place RS Phrase: the Place phrase dialog for the bar line nearest the playhead.</summary>
    [RelayCommand]
    private void PlacePhrase() => surfaces.ShellDialogs.PlaceMarkerAtPlayhead(PlaceMarkerKind.Phrase);

    [RelayCommand]
    private void SelectLikePattern() => surfaces.ShellDialogs.SelectionEdits.SelectSimilar();

    [RelayCommand]
    private void Copy() => _globalEditing.CopySelected(_chartEditor.FocusArea);

    [RelayCommand]
    private void Cut()
    {
        _globalEditing.CopySelected(_chartEditor.FocusArea);
        _globalEditing.DeleteSelected(_chartEditor.FocusArea);
    }

    [RelayCommand]
    private Task Paste() => PasteAtAsync(_projectState.CurrentTimeMs);

    /// <summary>Paste at an explicit chart time — the timeline context menu's
    /// "Paste here" captures its own click time rather than reading
    /// <c>LastPointerTimeMs</c> later, which may have moved while the menu was
    /// open.</summary>
    public void PasteAt(double timeMs) => _ = PasteAtAsync(timeMs);

    /// <summary>
    ///     Every user paste: a Guitar Pro copy on the system clipboard first (
    ///     <see cref="ImportMenuViewModel.TryPasteFromOtherAppAsync" />), else the
    ///     chart clipboard exactly as before.
    /// </summary>
    internal async Task PasteAtAsync(double timeMs)
    {
        var gridDivisor = _transport.GridDivisor;
        try
        {
            if (await surfaces.Imports.TryPasteFromOtherAppAsync(timeMs, gridDivisor)) return;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            services.Logger.Warning(AppLogCategory.Editing, "Paste from another program failed", ex);
        }

        _globalEditing.Paste(timeMs, gridDivisor);
    }

    /// <summary>Duplicate = copy + paste at <paramref name="timeMs" /> — ONE
    /// code path for the keybind (paste-at-mouse, <c>AppKeybindRegistrar</c>)
    /// and the timeline context menu's "Duplicate".</summary>
    public void DuplicateSelectionAt(double timeMs)
    {
        _globalEditing.CopySelected(_chartEditor.FocusArea);
        _globalEditing.Paste(timeMs, _transport.GridDivisor);
    }

    [RelayCommand]
    private void SelectAll()
    {
        if (_chartEditor.FocusArea == EditorFocusArea.TimelineEvents)
            _globalEditing.SelectAllEvents();
        else
            _globalEditing.SelectAllNotes();
    }

    [RelayCommand]
    private void DeleteSelection() => _globalEditing.DeleteSelected(_chartEditor.FocusArea);

    [RelayCommand]
    private void SnapSelected() => _globalEditing.SnapSelectedNotes(_transport.GridDivisor);

    [RelayCommand]
    private void SnapAll() => _globalEditing.SnapAllNotes(_transport.GridDivisor);

    [RelayCommand]
    private void ZoomIn() =>
        // Follow ON: historical zoom-around-playhead. Follow OFF: anchors on
        // the viewport center instead of the far-away playhead (0.16 6.6).
        TimelineNavigation.ApplyZoom(_projectState, _chartEditor, ChartEditorConstants.ZoomInFactor);

    [RelayCommand]
    private void ZoomOut() => TimelineNavigation.ApplyZoom(_projectState, _chartEditor, ChartEditorConstants.ZoomOutFactor);

    /// <summary>Toolbar/palette toggle for the decoupled timeline viewport
    /// (0.16 6.6). Turning Follow off freezes the view where it is; turning
    /// it back on snaps the view to the playhead.</summary>
    [RelayCommand]
    private void ToggleTimelineFollow() => _projectState.TimelineFollowsPlayhead = !_projectState.TimelineFollowsPlayhead;

    // The keybind, the menu and the palette all come here; the target is chosen by
    // TimelineWheelAdjuster.ApplyToSelection (selected sounds, then hand shapes, then the lyric).
    [RelayCommand]
    private void IncreaseLength() => AdjustSelectionLength(1);

    [RelayCommand]
    private void DecreaseLength() => AdjustSelectionLength(-1);

    private void AdjustSelectionLength(int deltaSteps)
    {
        if (adjustSelectionLength(deltaSteps)) _chartEditor.RequestRedraw();
    }

    [RelayCommand]
    private void ToggleBookmark(int index) => _chartEditor.ToggleBookmarkAtPlayhead(index);

    [RelayCommand]
    private void CopyStructureToOtherArrangements() =>
        _projectState.Show(_chartMaintenance.Structure.CopyStructureToOtherArrangements(surfaces.Project.FitCopiedStructure), _localization);
}
