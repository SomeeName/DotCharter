using DotCharter.Services.Editing.Proposals;

namespace DotCharter.Mcp.Tools;

// The phrase, section and riff library steps of propose_steps.

/// <summary>The fields of <see cref="OperationStepOp.CaptureRiff" /> and its planner.</summary>
internal sealed record CaptureRiffStepArg(
    ArrangementRef? Arrangement = null,
    int? Level = null,
    int? FromMeasure = null,
    int? ToMeasure = null,
    string? Name = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new CaptureRiffStep(McpStepReads.Span(c.Grid, Arrangement, Level, FromMeasure, ToMeasure), McpStepReads.Need(Name, "name"), c.Riffs);
}

/// <summary>The fields of <see cref="OperationStepOp.PasteRiff" /> and its planner.</summary>
internal sealed record PasteRiffStepArg(
    ArrangementRef? Arrangement = null,
    int? Level = null,
    string? At = null,
    string? Riff = null,
    string? Name = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new PasteRiffStep(McpStepReads.Target(McpStepReads.Need(Arrangement, "arrangement")), Level,
            McpStepReads.Position(c.Grid, McpStepReads.Need(At, "at")), Riff, Name, c.Riffs, c.Config());
}

/// <summary>The fields of <see cref="OperationStepOp.RenameRiff" /> and its planner.</summary>
internal sealed record RenameRiffStepArg(string? Riff = null, string? Name = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new RenameRiffStep(McpStepReads.Need(Riff, "riff"), McpStepReads.Need(Name, "name"), c.Riffs);
}

/// <summary>The fields of <see cref="OperationStepOp.DeleteRiff" /> and its planner.</summary>
internal sealed record DeleteRiffStepArg(string? Riff = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new DeleteRiffStep(McpStepReads.Need(Riff, "riff"), c.Riffs);
}

/// <summary>The fields of <see cref="OperationStepOp.PropagatePhrase" /> and its planner.</summary>
internal sealed record PropagatePhraseStepArg(ArrangementRef? Arrangement = null, int? Level = null, string? At = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new PropagatePhraseStep(McpStepReads.Target(McpStepReads.Need(Arrangement, "arrangement")), Level, McpStepReads.Position(c.Grid, McpStepReads.Need(At, "at")));
}

/// <summary>The fields of <see cref="OperationStepOp.StampSection" /> and its planner.</summary>
internal sealed record StampSectionStepArg(
    ArrangementRef? Arrangement = null,
    string? At = null,
    string? Section = null,
    string? Phrase = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new StampSectionStep(McpStepReads.Target(McpStepReads.Need(Arrangement, "arrangement")),
            McpStepReads.Position(c.Grid, McpStepReads.Need(At, "at")), McpStepReads.Need(Section, "section"), Phrase);
}

/// <summary>The fields of <see cref="OperationStepOp.RenameSection" /> and its planner.</summary>
internal sealed record RenameSectionStepArg(string? Section = null, string? Name = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new RenameSectionStep(McpStepReads.Need(Section, "section"), McpStepReads.Need(Name, "name"));
}

/// <summary>The fields of <see cref="OperationStepOp.DeleteSection" /> and its planner.</summary>
internal sealed record DeleteSectionStepArg(string? Section = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new DeleteSectionStep(McpStepReads.Need(Section, "section"));
}
