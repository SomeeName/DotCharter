namespace DotCharter.Services.Export;

/// <summary>What a project export gave: the package path and the build's warnings, or why nothing was built.</summary>
public sealed record ProjectExportResult(string? Path, IReadOnlyList<string> Warnings, string? Refusal)
{
    /// <summary>A result that built nothing, for <paramref name="reason" />.</summary>
    public static ProjectExportResult Refused(string reason) => new(null, [], reason);
}

/// <summary>
///     Builds the Rocksmith package of a saved project into its own <c>export/</c> folder with the build the export
///     dialog runs (<see cref="RocksmithPackageBuilder" />), for callers that have no dialog (the MCP server).
/// </summary>
public interface IRocksmithProjectExporter
{
    /// <summary>
    ///     Builds <paramref name="snapshot" /> (a copy: the build runs on a worker) beside <paramref name="projectPath" />.
    ///     <paramref name="audioLengthMs" /> is the song's audio length.
    /// </summary>
    Task<ProjectExportResult> ExportAsync(string projectPath, ChartProject snapshot, double audioLengthMs, CancellationToken cancellationToken);
}
