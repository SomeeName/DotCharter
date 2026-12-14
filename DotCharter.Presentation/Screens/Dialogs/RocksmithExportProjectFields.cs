using DotCharter.Core.Domain.Project;
using DotCharter.Services.Editing;
using DotCharter.Services.Export.Audio;
using DotCharter.Services.State;

namespace DotCharter.Presentation.Screens.Dialogs;

/// <summary>
///     The export dialog's per-song fields kept IN the project (key, preview audio, album art, output file, test
///     folder), together with the version and preview start the dialog also owns, as ONE undo step.
/// </summary>
internal static class RocksmithExportProjectFields
{
    /// <summary>What the dialog showed when it opened: a field left as it was is not written, so untouched defaults stay derived.</summary>
    internal readonly record struct Shown(string DlcKey, string PreviewAudio, string AlbumArt, string Output, string TestFolder, bool InvalidKey);

    public static void Commit(IHistoryService history, ChartData? chart, Shown screen, Shown opened, string version, string previewStart,
        string defaultTestFolder, string projectPath)
    {
        if (chart is null) return;
        var before = SongMetadataFields.From(chart);
        var after = before with
        {
            Version = version,
            PreviewStartMs = PreviewStartTime.TryParse(previewStart, out var previewStartMs) ? previewStartMs : before.PreviewStartMs,
            DlcKey = screen.DlcKey == opened.DlcKey || screen.InvalidKey ? before.DlcKey : screen.DlcKey.Trim(),
            ExportPreviewAudioPath = screen.PreviewAudio == opened.PreviewAudio ? before.ExportPreviewAudioPath : screen.PreviewAudio.Trim(),
            ExportOutputPath = screen.Output == opened.Output ? before.ExportOutputPath : screen.Output.Trim(),
            ExportTestFolder = screen.TestFolder == opened.TestFolder ? before.ExportTestFolder : TestFolder(screen.TestFolder, defaultTestFolder)
        };
        if (screen.AlbumArt != opened.AlbumArt) after = WithAlbumArt(after, screen.AlbumArt.Trim(), projectPath);
        if (after == before) return;
        history.Do(new SetSongMetadataAction(chart, before, after));
    }

    private static string? TestFolder(string shown, string defaultFolder) => shown.Trim() == defaultFolder ? null : shown.Trim();

    /// <summary>A cover inside the project folder is the song's cover (a relative path); any other stays an export-only choice.</summary>
    private static SongMetadataFields WithAlbumArt(SongMetadataFields fields, string art, string projectPath)
    {
        if (art.Length == 0) return fields with { ExportAlbumArtPath = "" };
        var folder = string.IsNullOrWhiteSpace(projectPath) ? null : Path.GetDirectoryName(Path.GetFullPath(projectPath));
        if (folder is not null && Path.IsPathRooted(art))
        {
            var relative = Path.GetRelativePath(folder, art);
            if (!relative.StartsWith("..", StringComparison.Ordinal) && !Path.IsPathRooted(relative))
                return fields with { CoverArtPath = relative, ExportAlbumArtPath = "" };
        }

        return fields with { ExportAlbumArtPath = art };
    }
}
