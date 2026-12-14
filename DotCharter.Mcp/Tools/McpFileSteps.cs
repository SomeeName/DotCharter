using DotCharter.Services.Editing.Proposals;

namespace DotCharter.Mcp.Tools;

// The File menu steps of propose_steps: RS XML, Guitar Pro and MIDI import, tab attach, package fields, and the audio commands (attach audio, audio from YouTube, separate stems). Paths are checked against the project folder.

/// <summary>The fields of <see cref="OperationStepOp.ImportRsXml" /> and its planner.</summary>
internal sealed record ImportRsXmlStepArg(string? Path = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new ImportRsXmlStep(McpFilePaths.ExistingFile(c.Chart.ProjectPath, McpStepReads.Need(Path, "path")), c.Config());
}

/// <summary>The fields of <see cref="OperationStepOp.SetPackageMetadata" /> and its planner.</summary>
internal sealed record SetPackageMetadataStepArg(
    string? DlcKey = null,
    string? ArtistSort = null,
    string? TitleSort = null,
    string? AlbumSort = null,
    string? Cover = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new SetPackageMetadataStep(new PackageMetadataChange(DlcKey, ArtistSort,
            TitleSort, AlbumSort, Cover is null ? null : McpFilePaths.ProjectCover(c.Chart.ProjectPath, Cover)));
}

/// <summary>The fields of <see cref="OperationStepOp.ImportGuitarPro" /> and its planner.</summary>
internal sealed record ImportGuitarProStepArg(
    string? Path = null,
    int[]? Tracks = null,
    bool? ReplaceGrid = null,
    ArrangementRef? Arrangement = null,
    bool? KeepTab = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new ImportGuitarProStep(McpFilePaths.ExistingFile(c.Chart.ProjectPath, McpStepReads.Need(Path, "path")),
            Tracks, ReplaceGrid ?? false, c.Config(), c.Chart.ProjectPath, Arrangement is { } into ? McpStepReads.Target(into) : null, KeepTab ?? true);
}

/// <summary>The fields of <see cref="OperationStepOp.ImportMidi" /> and its planner.</summary>
internal sealed record ImportMidiStepArg(
    string? Path = null,
    int? Track = null,
    bool? IncludeDrums = null,
    bool? ReplaceGrid = null,
    ArrangementRef? Arrangement = null,
    string? Name = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new ImportMidiStep(McpFilePaths.ExistingFile(c.Chart.ProjectPath, McpStepReads.Need(Path, "path")),
            Track, IncludeDrums ?? false, ReplaceGrid ?? false, McpFileSteps.TemplateIndex(c.Chart, Arrangement), Name ?? "MIDI draft");
}

/// <summary>The fields of <see cref="OperationStepOp.AttachAudio" /> and its planner.</summary>
internal sealed record AttachAudioStepArg(string? Path = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new AttachAudioStep(McpFilePaths.ExistingFile(c.Chart.ProjectPath, McpStepReads.Need(Path, "path")));
}

/// <summary>The fields of <see cref="OperationStepOp.AttachYoutubeAudio" /> and its planner.</summary>
internal sealed record AttachYoutubeAudioStepArg(string? Url = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        McpFileSteps.Refused(McpFileSteps.Media(c.Media).YoutubeRefusal(McpStepReads.Need(Url, "url"))) ??
            new AttachYoutubeAudioStep(Url!);
}

/// <summary>The fields of <see cref="OperationStepOp.SeparateStems" /> and its planner.</summary>
internal sealed record SeparateStemsStepArg : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        McpFileSteps.Refused(McpFileSteps.Media(c.Media).StemsRefusal()) ?? new SeparateStemsStep();
}

/// <summary>The fields of <see cref="OperationStepOp.AttachTab" /> and its planner.</summary>
internal sealed record AttachTabStepArg(string? Path = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new AttachTabStep(McpFilePaths.ExistingFile(c.Chart.ProjectPath, McpStepReads.Need(Path, "path")));
}

/// <summary>The checks the File menu steps share: a refused audio command and the arrangement a MIDI draft follows.</summary>
internal static class McpFileSteps
{
    internal static ChartOperationStep? Refused(string? reason) => reason is null ? null : throw new McpToolException(reason);

    internal static IProjectMediaCommands Media(IProjectMediaCommands? media) => media ?? throw new McpToolException("the app's audio commands are not available here");

    // The arrangement whose tuning a MIDI draft's frets follow; the first one when none is named.
    internal static int TemplateIndex(IMcpOpenChart chart, ArrangementRef? named)
    {
        if (named is null) return 0;
        var project = McpChartScope.RequireProject(chart);
        return named.Arrangement >= 0 && named.Arrangement < project.Arrangements.Count &&
               project.Arrangements[named.Arrangement].Name == named.ArrangementName
            ? named.Arrangement
            : throw new McpToolException($"there is no arrangement {named.Arrangement} named \"{named.ArrangementName}\"");
    }
}
