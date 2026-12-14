using System.Xml.Linq;
using DotCharter.Services.Editing.Maintenance;
using DotCharter.Services.Import.Audio;

namespace DotCharter.Services.Parsing.Rscp;

/// <summary>
///     The one-time shift for a chart timed against an MP3 decode that kept the encoder delay.
/// </summary>
/// <remarks>
///     A decode that keeps a LAME MP3's priming plays it 39.2 ms late at 44.1 kHz, and a chart
///     made against it is 39.2 ms late too. The engine starts an MP3 where its audio starts, so
///     a project without <c>dcAudioTiming</c> whose song is such an MP3 moves everything timed
///     earlier by what the engine drops
///     (<see cref="Mp3Priming" />). Each stem keeps its place against the song: it moves by the
///     song's shift, less whatever the engine now drops from the stem itself (a WAV stem
///     drops nothing; an MP3 stem drops its own priming).
///     <para>
///         Only a DotCharter file is shifted: Charter's own <c>.rscp</c> was timed in Charter,
///         not against this engine. A WAV, FLAC, Vorbis or Opus song moves nothing. When the
///         song file cannot be found the project is left as it was and keeps
///         <c>dcAudioTiming</c> 0, so the shift happens on the first open that finds it.
///         Once shifted the project carries <see cref="ChartProject.CurrentAudioTiming" />, and
///         the next save records it.
///     </para>
/// </remarks>
public static class Mp3PrimingMigration
{
    /// <summary>The shift applied, in ms (negative = earlier), or 0 when nothing moved.</summary>
    public static double Apply(XDocument doc, string filePath, ChartProject project, Func<string, Mp3PrimingInfo?>? read = null)
    {
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(project);
        if (project.AudioTiming >= ChartProject.CurrentAudioTiming) return 0;
        if (!IsDotCharterFile(doc, filePath))
        {
            project.AudioTiming = ChartProject.CurrentAudioTiming;
            return 0;
        }

        if (!IsMp3Name(project.AudioFileName))
        {
            project.AudioTiming = ChartProject.CurrentAudioTiming;
            return 0;
        }

        read ??= Mp3Priming.Read;
        var directory = Path.GetDirectoryName(Path.GetFullPath(filePath));
        var song = ProjectRelativePath.TryResolve(directory, project.AudioFileName);
        if (song == null || !File.Exists(song)) return 0;

        project.AudioTiming = ChartProject.CurrentAudioTiming;
        var songShift = read(song)?.SkipMs ?? 0;
        if (songShift <= 0) return 0;

        SilenceSpliceTimeline.Move(project, -songShift);
        foreach (var stem in project.Stems)
        {
            var path = ProjectRelativePath.TryResolve(directory, stem.Path);
            var stemShift = path != null && File.Exists(path) ? read(path)?.SkipMs ?? 0 : 0;
            stem.Offset += stemShift - songShift;
        }

        return -songShift;
    }

    /// <summary>
    ///     Whether the writer records <c>dcAudioTiming</c>: for an MP3 song, where its absence would shift
    ///     the chart, and for a value that is not the current one. Any other project's file stays as it was.
    /// </summary>
    public static bool Records(ChartProject project) =>
        project.AudioTiming != ChartProject.CurrentAudioTiming || IsMp3Name(project.AudioFileName);

    private static bool IsMp3Name(string? audio) =>
        Path.GetExtension(audio ?? "").Equals(".mp3", StringComparison.OrdinalIgnoreCase);

    /// <summary>A file DotCharter wrote: a <c>.dcproj</c>, or a <c>.rscp</c> carrying any of its <c>dc*</c> nodes.</summary>
    private static bool IsDotCharterFile(XDocument doc, string filePath) =>
        ProjectFiles.IsProject(filePath) ||
        doc.Root?.Elements().Any(e => e.Name.LocalName.StartsWith("dc", StringComparison.Ordinal)) == true;
}
