// File exports: Guitar Pro, Editor on Fire, the sheet-music PDF and the
// one-key highway screenshot.
using CommunityToolkit.Mvvm.Input;
using DotCharter.Services.Export;
using DotCharter.Services.Export.Sheet;
using DotCharter.Services.Export.Validation;
using DotCharter.Services.Parsing.Eof;
using DotCharter.Tone.UI.ViewModels.Shell;
using DotCharter.UI.ViewModels.Editor;

namespace DotCharter.UI.ViewModels.Shell;

/// <summary>
///     File ▸ Export (Guitar Pro, Editor on Fire, sheet-music PDF), exposed as
///     <c>MainWindowViewModel.Export</c>. Each export
///     snapshots the chart on the UI thread and serializes it on a worker; the
///     save picker and the written file go through the same two storage
///     services File ▸ Open Recent and Attach audio use
///     (<see cref="IFileStorageService" />, <see cref="IExportTargetWriter" />).
/// </summary>
public sealed partial class ExportMenuViewModel : ViewModelBase
{
    private readonly ProjectState _projectState;
    private readonly SheetMusicPaneViewModel _sheetMusicPane;
    private readonly IChartEditorSurface _chartEditor;
    private readonly IAppLogger _logger;
    private readonly ILocalizationService _localization;
    private readonly IFileStorageService? _fileStorage;
    private readonly IConfigurationService _config;
    private readonly IExportTargetWriter _exportFiles;

    public ExportMenuViewModel(
        ProjectState projectState,
        SheetMusicPaneViewModel sheetMusicPane,
        IChartEditorSurface chartEditor,
        IAppLogger logger,
        ILocalizationService localization,
        IConfigurationService config,
        IFileStorageService? fileStorage = null,
        IExportTargetWriter? exportFiles = null)
    {
        _config = config;
        _projectState = projectState;
        _sheetMusicPane = sheetMusicPane;
        _chartEditor = chartEditor;
        _logger = logger;
        _localization = localization;
        _fileStorage = fileStorage;
        _exportFiles = exportFiles ?? new ExportTargetWriter();
    }

    /// <summary>
    /// Play-only content is never exported: refused before the save picker opens,
    ///     with the guard's localized message. Each exporter refuses again on its own.
    /// </summary>
    private bool RefusedAsPlayOnly()
    {
        var playOnly = PlayOnlyExportGuard.IsPlayOnly(_projectState.ActiveProject) ||
                       PlayOnlyExportGuard.IsPlayOnly(_projectState.ActiveArrangement);
        if (!playOnly) return false;
        _projectState.SetMessage(_localization[PlayOnlyExportGuard.MessageKey], StatusSeverity.Error);
        _logger.Info(AppLogCategory.Project, "Export refused: the chart is play-only.");
        return true;
    }

    /// <summary>Exports the active arrangement level as a Guitar Pro .gp file.</summary>
    [RelayCommand]
    private async Task ExportGuitarPro()
    {
        if (RefusedAsPlayOnly()) return;
        var arrangement = _projectState.ActiveArrangement;
        var level = _projectState.ActiveLevel;
        if (_fileStorage == null || arrangement == null || level == null || _projectState.Beats.Count == 0)
        {
            _projectState.SetMessage(_localization["GpExport_NoChart"]);
            return;
        }

        // The pre-export check the Rocksmith export runs, limited to what a .gp needs (a sound on
        // a string the tuning has): a crafted chart is refused before the picker opens, with the
        // finding the charter can act on.
        var blocking = new ChartExportValidator().ValidateGuitarPro(arrangement, level, _projectState.Beats)
            .FirstOrDefault(f => f.Severity == ExportFindingSeverity.Error);
        if (blocking != null)
        {
            _projectState.SetMessage(_localization.Format(
                "GpExport_Failed", ExportFindingFormatter.FormatMessage(blocking, _localization)), StatusSeverity.Error);
            _logger.Warning(AppLogCategory.Project, $"Guitar Pro export refused: {blocking.MessageKey} ({blocking.Detail}).");
            return;
        }

        var project = _projectState.ActiveProject;
        var chart = project?.Chart;
        var baseName = SafeFileName.Make(
            chart?.SongName is { Length: > 0 } song ? $"{song} - {arrangement.Name}" : arrangement.Name);

        var path = await _fileStorage.SaveFilePickerAsync(
            _localization["GpExport_Title"],
            baseName + ".gp",
            new[] { new FilePickerFilter("Guitar Pro", new[] { "*.gp" }) },
            _config.StartDirectory(c => c.LastExportDir));
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        _config.RememberDirectory(path, (c, d) => c.LastExportDir = d);

        // A load while the picker is open replaces the beat map underneath the captured arrangement.
        if (!ReferenceEquals(project, _projectState.ActiveProject) ||
            !ReferenceEquals(arrangement, _projectState.ActiveArrangement) ||
            !ReferenceEquals(level, _projectState.ActiveLevel))
        {
            return;
        }

        try
        {
            // Capture-then-worker, the same ordering contract the save path
            // uses: GpExporter.Export serializes the whole arrangement and
            // writes the file synchronously, so running it inline froze the UI
            // thread for the duration. Running it on a worker over the LIVE
            // collections would instead race the editor, so snapshot first —
            // ChartProjectCloner is the single source of truth for that.
            var (arrangementSnapshot, levelSnapshot) = SnapshotForExport(arrangement, level);
            var beats = _projectState.Beats.ToList();
            var songName = chart?.SongName;
            var artist = chart?.Artist;
            await Task.Run(() => DotCharter.Services.Export.GuitarPro.GpExporter.Export(
                arrangementSnapshot, levelSnapshot, beats, path, songName, artist));
            _projectState.SetMessage(_localization.Format(
                "GpExport_Done", Path.GetFileName(path)), StatusSeverity.Success);
            _logger.Info(AppLogCategory.Project, $"Guitar Pro export written. Path='{path}'.");
        }
        catch (Exception ex)
        {
            _logger.Error(AppLogCategory.Project, $"Guitar Pro export failed. Path='{path}'.", ex);
            _projectState.SetMessage(_localization.Format(
                "GpExport_Failed", ex.Message), StatusSeverity.Error);
        }
    }

    /// <summary>Exports the whole project as an Editor on Fire (.eof) project.</summary>
    [RelayCommand]
    private async Task ExportEditorOnFire()
    {
        if (RefusedAsPlayOnly()) return;
        // The .eof carries the vocals: a lyric draft still in its text box goes in first.
        _chartEditor.CommitPendingEdits();
        var project = _projectState.ActiveProject;
        if (_fileStorage == null || project == null || _projectState.Beats.Count == 0)
        {
            _projectState.SetMessage(_localization["EofExport_NoChart"]);
            return;
        }

        var baseName = SafeFileName.Make(project.Chart.SongName);
        if (string.IsNullOrWhiteSpace(baseName))
        {
            baseName = "chart";
        }

        var path = await _fileStorage.SaveFilePickerAsync(
            _localization["EofExport_Title"],
            baseName + ".eof",
            new[] { new FilePickerFilter("Editor on Fire", new[] { "*.eof" }) },
            _config.StartDirectory(c => c.LastExportDir));
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        _config.RememberDirectory(path, (c, d) => c.LastExportDir = d);

        try
        {
            // Snapshot, then serialize + write on a worker — see ExportGuitarPro.
            var snapshot = ChartProjectCloner.Clone(project);
            var slideInFrets = _config.LoadAppConfig().ExportSlideInFretDistance;
            var result = await Task.Run(
                () => DotCharter.Services.Parsing.Eof.EofExporter.ExportToFile(snapshot, path, slideInFretDistance: slideInFrets));
            var losses = EofLossSummary.From(result.Report);
            ReportEofExport(Path.GetFileName(path), losses);
            _logger.Info(AppLogCategory.Project,
                $"EOF export written. Path='{path}', approximated={losses.Approximated}, dropped={losses.Dropped}" +
                (losses.IsLossless ? "." : $" ({losses.LogLine()})."));
            foreach (var note in result.Report.Notes)
            {
                _logger.Info(AppLogCategory.Project, $"EOF export {note.Kind}: {note.Subject} — {note.Message}");
            }
        }
        catch (Exception ex)
        {
            _logger.Error(AppLogCategory.Project, $"EOF export failed. Path='{path}'.", ex);
            _projectState.SetMessage(_localization.Format(
                "EofExport_Failed", ex.Message), StatusSeverity.Error);
        }
    }

    /// <summary>
    ///     Lossy is a Warning: the file landed, but not everything in it did. The rail says how
    ///     many places, counted as the export's report counts them; the log names each one.
    /// </summary>
    internal void ReportEofExport(string fileName, EofLossSummary losses)
    {
        if (losses.IsLossless)
        {
            _projectState.SetMessage(_localization.Format("EofExport_Done", fileName), StatusSeverity.Success);
            return;
        }

        var message = _localization.PluralWith("EofExport_DoneLossyOne", "EofExport_DoneLossy",
            losses.Total, fileName, losses.Total);
        _projectState.SetMessage(message, StatusSeverity.Warning);
    }

    /// <summary>Exports the active arrangement level as a printable sheet-music PDF (A4/Letter).</summary>
    [RelayCommand]
    private async Task ExportSheetPdf()
    {
        if (RefusedAsPlayOnly()) return;
        var arrangement = _projectState.ActiveArrangement;
        var level = _projectState.ActiveLevel;
        if (_fileStorage == null || arrangement == null || level == null || _projectState.Beats.Count == 0)
        {
            _projectState.SetMessage(_localization["SheetPdf_NoChart"]);
            return;
        }

        var project = _projectState.ActiveProject;
        var chart = project?.Chart;
        var baseName = SafeFileName.Make(
            chart?.SongName is { Length: > 0 } song ? $"{song} - {arrangement.Name}" : arrangement.Name);

        var path = await _fileStorage.SaveFilePickerAsync(
            _localization["SheetPdf_Title"],
            baseName + ".pdf",
            new[] { new FilePickerFilter("PDF", new[] { "*.pdf" }) },
            _config.StartDirectory(c => c.LastExportDir));
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        _config.RememberDirectory(path, (c, d) => c.LastExportDir = d);

        if (!ReferenceEquals(project, _projectState.ActiveProject) ||
            !ReferenceEquals(arrangement, _projectState.ActiveArrangement) ||
            !ReferenceEquals(level, _projectState.ActiveLevel))
        {
            return;
        }

        try
        {
            var format = DefaultPageFormat();
            var staves = Math.Clamp(_sheetMusicPane.SheetStaves, 0, 2);
            // Capture-then-worker, the same ordering contract ExportGuitarPro
            // and ExportEditorOnFire use. The alphaTex build inside the exporter
            // now runs on a worker, so handing it the LIVE arrangement and the
            // live Beats collection would let it walk them while the editor
            // mutates them — an ObservableCollection enumerated off-thread
            // throws, and the beat map it reads is the one the whole export is
            // positioned against. ChartProjectCloner is the single source of
            // truth for the snapshot.
            var (arrangementSnapshot, levelSnapshot) = SnapshotForExport(arrangement, level);
            var projectSnapshot = _projectState.ActiveProject is { } live
                ? ChartProjectCloner.Clone(live)
                : null;
            var beatsSnapshot = _projectState.Beats.ToList();
            // ExportToFileAsync owns the stream: it renders into a sibling .tmp
            // and only swaps a COMPLETE document into place. Opening `path`
            // here with FileMode.Create truncated the user's existing PDF the
            // moment the export started, so any failure downstream left a
            // zero-byte file where a good one had been.
            await new SheetPdfExporter(_localization, _sheetMusicPane.ChordNaming).ExportToFileAsync(
                projectSnapshot, arrangementSnapshot, levelSnapshot, beatsSnapshot, staves, format, path);
            _projectState.SetMessage(_localization.Format(
                "SheetPdf_Done", Path.GetFileName(path)), StatusSeverity.Success);
            _logger.Info(AppLogCategory.Project, $"Sheet PDF export written. Path='{path}'.");
        }
        catch (Exception ex)
        {
            _logger.Error(AppLogCategory.Project, $"Sheet PDF export failed. Path='{path}'.", ex);
            _projectState.SetMessage(_localization.Format(
                "SheetPdf_Failed", ex.Message), StatusSeverity.Error);
        }
    }

    /// <summary>
    ///     Deep-copies an arrangement + the level being exported so a worker can
    ///     serialize them while the user keeps editing.
    ///     <c>ChartProjectCloner</c> is the single source of truth for
    ///     snapshotting — never hand-roll one. The level is taken BY INDEX out
    ///     of the cloned arrangement rather than cloned separately, so the two
    ///     stay the same object graph.
    /// </summary>
    private static (Arrangement Arrangement, ChartLevel Level) SnapshotForExport(
        Arrangement arrangement, ChartLevel level)
    {
        var levelIndex = arrangement.Levels.IndexOf(level);
        var clonedArrangement = ChartProjectCloner.CloneArrangement(arrangement);
        var clonedLevel = levelIndex >= 0 && levelIndex < clonedArrangement.Levels.Count
            ? clonedArrangement.Levels[levelIndex]
            : ChartProjectCloner.CloneLevel(level);
        return (clonedArrangement, clonedLevel);
    }

    /// <summary>A4 everywhere except the US/Canada Letter regions — a sensible default that
    /// still satisfies "tuned for A4/Letter" without an extra dialog.</summary>
    private static SheetPageFormat DefaultPageFormat()
    {
        try
        {
            var region = System.Globalization.RegionInfo.CurrentRegion.TwoLetterISORegionName;
            return region is "US" or "CA"
                ? SheetPageFormat.Letter
                : SheetPageFormat.A4;
        }
        catch
        {
            return SheetPageFormat.A4;
        }
    }

}
