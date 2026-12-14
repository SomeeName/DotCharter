using DotCharter.Services.Package.DcSong;
using DotCharter.Services.Parsing.Rscp;

namespace DotCharter.Services.Editing.Tones;

/// <summary>
///     Reads the tones saved in DotCharter's own files for the Tone designer's import: a <c>.dcsong</c> song package
///     and a project (<c>.dcproj</c>, or a <c>.rscp</c>; one written by Charter simply has none). Neither needs the
///     add-on or any key. The project's tones are shared by all its arrangements, so the project-level list is every
///     arrangement's tones. Nothing is written; only tone bodies come back.
/// </summary>
public static class DotCharterToneFiles
{
    /// <summary>The picker patterns of the files read here.</summary>
    public static readonly IReadOnlyList<string> Patterns = ["*" + DcSongFormat.Extension, ProjectFiles.Pattern, CharterRscp.Pattern];

    /// <summary>True for a path this reader takes, told by its extension: a <c>.dcsong</c> is a zip and would otherwise look like a game package.</summary>
    public static bool Handles(string? path) => IsSongPackage(path) || ProjectFiles.IsOpenable(path);

    /// <summary>
    ///     The tones in the file, off the calling thread. A broken <c>.dcsong</c> throws <see cref="DcSongReadException" />
    ///     (from the untrusted package reader); a broken project throws what the project parser throws.
    /// </summary>
    public static Task<IReadOnlyList<ToneDefinition>> ReadAsync(string path, IAppLogger? logger = null, CancellationToken cancellationToken = default) =>
        Task.Run(() => Read(path, logger), cancellationToken);

    /// <summary>The tones in the file, each a copy, in the file's order.</summary>
    public static IReadOnlyList<ToneDefinition> Read(string path, IAppLogger? logger = null) =>
        [.. ReadChart(path, logger).ToneDefinitions.Select(t => new ToneDefinition { Key = t.Key, Name = t.Name, Json = t.Json })];

    /// <summary>The whole chart of the file, read-only: its tones, who uses them and the song they belong to.</summary>
    public static ChartProject ReadChart(string path, IAppLogger? logger = null) =>
        // The project parser resolves any file the project names through ProjectRelativePath, and the package
        // reader refuses a chart that names files outside the package; the tones themselves carry no paths.
        IsSongPackage(path) ? ReadPackagedChart(path, logger) : Parser(logger).Load(path);

    private static bool IsSongPackage(string? path) => path?.EndsWith(DcSongFormat.Extension, StringComparison.OrdinalIgnoreCase) == true;

    private static RscpChartSerializer Parser(IAppLogger? logger) => logger == null ? new RscpChartSerializer() : new RscpChartSerializer(logger);

    private static ChartProject ReadPackagedChart(string path, IAppLogger? logger)
    {
        using var package = DcSongPackage.Open(path);
        return package.LoadChart(logger);
    }
}
