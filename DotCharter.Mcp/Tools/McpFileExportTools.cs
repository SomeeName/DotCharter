using DotCharter.Localization;
using DotCharter.Services.Editing.ChordShapes;
using DotCharter.Services.Export;
using DotCharter.Services.Export.GuitarPro;
using DotCharter.Services.Infrastructure.Storage;
using DotCharter.Services.Package.DcSong;
using DotCharter.Services.Export.Sheet;
using DotCharter.Services.Export.Validation;
using DotCharter.Services.Parsing.Eof;
using DotCharter.Tone.Diagnostics;

namespace DotCharter.Mcp.Tools;

/// <summary>
///     <c>export_guitar_pro</c>, <c>export_eof</c>, <c>export_sheet_pdf</c> and <c>export_dcsong</c>: File ▸ Export's writers, run over a copy taken on the
///     UI thread and written off it, into the project's own <c>export/</c> folder and nowhere else. They change no chart data, so
///     they are not proposals and cannot be undone; a file of the same name in that folder is replaced.
/// </summary>
internal sealed class McpFileExportTools(IUiDispatcher ui, IMcpOpenChart chart, IChordNamingPolicy naming, ILocalizationService? text = null,
    IDcSongExporter? dcSong = null)
{
    private readonly ILocalizationService _text = text ?? new McpEnglishText();

    public async Task<object> GuitarProAsync(ExportLevelArgs a)
    {
        var (copy, arrangement, level, path) = await CopyLevelAsync(a, ".gp");
        var blocking = new ChartExportValidator().ValidateGuitarPro(arrangement, level, copy.Beats)
            .FirstOrDefault(f => f.Severity == ExportFindingSeverity.Error);
        if (blocking != null) throw new McpToolException($"nothing was exported: {ExportFindingFormatter.FormatMessage(blocking, _text)}");
        await Task.Run(() => GpExporter.Export(arrangement, level, copy.Beats, path, copy.Chart.SongName, copy.Chart.Artist));
        return new { status = "exported", path };
    }

    public async Task<object> EofAsync()
    {
        var (copy, path) = await ui.InvokeAsync(() =>
        {
            var project = Exportable();
            return (ChartProjectCloner.Clone(project, retainIdentities: true), McpFilePaths.ExportFile(chart.ProjectPath, project.Chart.SongName, ".eof"));
        });
        var result = await Task.Run(() => EofExporter.ExportToFile(copy, path));
        return new { status = "exported", path, losses = result.Report.Notes.Select(n => n.Message).Take(50).ToList() };
    }

    public async Task<object> SheetPdfAsync(ExportLevelArgs a)
    {
        var (copy, arrangement, level, path) = await CopyLevelAsync(a, ".pdf");
        var staves = Math.Clamp(a.Staves ?? 2, 0, 2);
        await new SheetPdfExporter(_text, naming).ExportToFileAsync(copy, arrangement, level, copy.Beats, staves,
            a.Letter == true ? SheetPageFormat.Letter : SheetPageFormat.A4, path);
        return new { status = "exported", path };
    }

    public async Task<object> DcSongAsync(ExportDcSongArgs a)
    {
        var (copy, audio, folder, path) = await ui.InvokeAsync(() =>
        {
            var project = Exportable();
            if (dcSong is null) throw new McpToolException("the .dcsong export is not available here");
            var name = $"{project.Chart.Artist} - {project.Chart.SongName}".Trim(' ', '-');
            var path = McpFilePaths.ExportFile(chart.ProjectPath, name.Length == 0 ? "song" : name, DcSongFormat.Extension);
            return (ChartProjectCloner.Clone(project, retainIdentities: true), chart.AudioFile,
                ProjectFolderLayout.ProjectDirectory(chart.ProjectPath), path);
        });
        var probe = await dcSong!.ProbeAsync(new DcSongProbeRequest(audio, folder, [.. copy.Stems]));
        if (!probe.EncoderAvailable) throw new McpToolException("ffmpeg is not installed, so no .dcsong can be written; the charter sets it up in Settings");
        if (!probe.AudioExists || probe.AudioPath is not { } audioPath) throw new McpToolException("the song has no audio file to package");
        try
        {
            var result = await dcSong.WriteAsync(new DcSongWriteRequest
            {
                Project = copy,
                AudioPath = audioPath,
                OutputPath = path,
                Lossless = a.Lossless == true,
                ProjectDirectory = folder,
                Stems = a.Stems == false ? [] : [.. probe.Stems.Select(s => new DcSongStemSource(s.Name, s.SourcePath, s.Original))]
            }, null, CancellationToken.None);
            return new { status = "exported", path = result.OutputPath, bytes = result.PackageBytes, warnings = result.Warnings.Select(w => w.ToString()).ToList() };
        }
        catch (DcSongWriteException ex)
        {
            throw new McpToolException($"nothing was exported: {ex.Message}");
        }
    }

    // The project, refused when there is none, it has no beats or it may only be played (a package's chart).
    private ChartProject Exportable()
    {
        var project = McpChartScope.RequireProject(chart);
        if (project.Beats.Count == 0) throw new McpToolException("the chart has no beats to export");
        return PlayOnlyExportGuard.IsPlayOnly(project)
            ? throw new McpToolException("this chart came from a package and may only be played, not exported")
            : project;
    }

    private Task<(ChartProject Copy, Arrangement Arrangement, ChartLevel Level, string Path)> CopyLevelAsync(ExportLevelArgs a, string extension) =>
        ui.InvokeAsync(() =>
        {
            Exportable();
            var scope = McpChartScope.Open(chart, a.Arrangement, a.ArrangementName, a.Level);
            if (scope.Arrangement.Levels.Count == 0) throw new McpToolException($"\"{scope.Arrangement.Name}\" has no levels to export");
            var copy = ChartProjectCloner.Clone(scope.Project, retainIdentities: true);
            var arrangement = copy.Arrangements[scope.ArrangementIndex];
            var song = scope.Project.Chart.SongName;
            var name = song is { Length: > 0 } ? $"{song} - {arrangement.Name}" : arrangement.Name;
            return (copy, arrangement, arrangement.Levels[scope.LevelIndex], McpFilePaths.ExportFile(chart.ProjectPath, name, extension));
        });
}
