using System.Security.Cryptography;
using DotCharter.Services.Infrastructure;

namespace DotCharter.Services.Parsing.GuitarPro;

/// <summary>
///     Decides whether a chart plays a Guitar Pro tab's own audio track, so the import can line the beat map up with the
///     tab's sync points (<see cref="GpBeatMapBuilder" />). It does when the project's audio file is byte for byte the
///     file the tab's audio track was made from (the tab stores that file's SHA-1), or the copy the tab keeps inside its
///     <c>.gp</c> archive. Any other recording keeps the score's tempo map: the sync points would not fit it.
/// </summary>
public static class GpTabAudio
{
    /// <summary>
    ///     True when <paramref name="projectAudioPath" /> is the tab's audio. False when the tab has no sync point, no
    ///     audio track, or either file cannot be read.
    /// </summary>
    public static bool IsProjectAudio(GpImportMetadata meta, string? gpFilePath, string? projectAudioPath)
    {
        ArgumentNullException.ThrowIfNull(meta);
        return meta.SyncPoints.Count > 0 && MatchesTabAudio(meta, gpFilePath, projectAudioPath);
    }

    /// <summary>
    ///     True when <paramref name="audioPath" /> is byte for byte the tab's audio track (its source file or the copy in the
    ///     archive), sync points or not. False when the tab has no audio track or either file cannot be read.
    /// </summary>
    public static bool MatchesTabAudio(GpImportMetadata meta, string? gpFilePath, string? audioPath)
    {
        ArgumentNullException.ThrowIfNull(meta);
        if (string.IsNullOrWhiteSpace(audioPath) || !File.Exists(audioPath)) return false;
        try
        {
            var audio = Sha1Of(audioPath);
            if (meta.AudioOriginalSha1.Length > 0 && string.Equals(audio, meta.AudioOriginalSha1, StringComparison.OrdinalIgnoreCase))
                return true;
            var embedded = EmbeddedSha1(gpFilePath, meta.AudioEntryPath);
            return embedded != null && string.Equals(audio, embedded, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return false;
        }
    }

    private static string Sha1Of(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA1.HashData(stream));
    }

    /// <summary>The SHA-1 of the audio the tab keeps in its archive; null when there is none (a <c>.gpx</c> has none).</summary>
    private static string? EmbeddedSha1(string? gpFilePath, string entryPath)
    {
        if (string.IsNullOrWhiteSpace(gpFilePath) || entryPath.Length == 0 || !File.Exists(gpFilePath) || GpxContainer.IsGpx(gpFilePath))
            return null;
        using var archive = GpImporter.OpenArchive(gpFilePath, ImportSizeLimits.GpArchiveMaxEntries);
        var entry = archive.GetEntry(entryPath) ?? archive.Entries.FirstOrDefault(e =>
            string.Equals(e.FullName.Replace('\\', '/'), entryPath.Replace('\\', '/'), StringComparison.OrdinalIgnoreCase));
        if (entry == null || ImportSizeLimits.Exceeds(entry.Length, ImportSizeLimits.WavFileBytes)) return null;
        using var stream = entry.Open();
        return Convert.ToHexString(SHA1.HashData(stream));
    }
}
