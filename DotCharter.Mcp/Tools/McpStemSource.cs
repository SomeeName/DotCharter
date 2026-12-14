using DotCharter.Analysis.Features;
using DotCharter.Services.Audio.Features;

namespace DotCharter.Mcp.Tools;

/// <summary>
///     The stem a stem check reads and its shared analysis (<see cref="StemPitchTrackStore" />): declared in the project,
///     on disk, never the mix and never an Opus playback file. Never separates stems.
/// </summary>
internal static class McpStemSource
{
    /// <summary>The project's declared stems, copied on the UI thread.</summary>
    public static List<Stem> Declared(ChartProject project) => [.. project.Stems.Select(x => new Stem { Name = x.Name, Path = x.Path, Offset = x.Offset })];

    /// <summary>Resolves and reads the stem off the UI thread; a tool error with a plain reason when it cannot.</summary>
    public static (AudioFeatureSource Source, StemAnalysis Analysis) Load(StemPitchTrackStore store, string? stem, IReadOnlyList<Stem> declared, string projectPath,
        string? audioFile, CancellationToken cancellationToken)
    {
        AudioFeatureSource source;
        try
        {
            source = StemPitchTrackStore.Resolve(stem, declared, projectPath.Length > 0 ? projectPath : null, audioFile);
        }
        catch (InvalidOperationException ex)
        {
            throw new McpToolException(ex.Message);
        }

        try
        {
            return (source, store.ReadAnalysis(source.Path, StemPitchTrackOptions.Default, cancellationToken));
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or NotSupportedException or UnauthorizedAccessException)
        {
            throw new McpToolException($"the {source.Name} stem could not be read: {ex.Message}");
        }
    }
}
