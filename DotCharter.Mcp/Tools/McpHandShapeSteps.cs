using DotCharter.Services.Editing.Proposals;

namespace DotCharter.Mcp.Tools;

// The hand-shape steps of propose_steps: resize, split, merge and remove a hand shape, and the grip generators.

/// <summary>The fields of <see cref="OperationStepOp.SetHandShapeSpan" /> and its planner.</summary>
internal sealed record SetHandShapeSpanStepArg(
    ArrangementRef? Arrangement = null,
    int? Level = null,
    string? At = null,
    string? Start = null,
    string? End = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new SetHandShapeSpanStep(McpStepReads.Target(McpStepReads.Need(Arrangement, "arrangement")), Level,
            McpStepReads.Position(c.Grid, McpStepReads.Need(At, "at")), Start is { } start ? McpStepReads.Position(c.Grid, start) : null, End is { } end ? McpStepReads.Position(c.Grid, end) : null, c.Config());
}

/// <summary>The fields of <see cref="OperationStepOp.SplitHandShape" /> and its planner.</summary>
internal sealed record SplitHandShapeStepArg(
    ArrangementRef? Arrangement = null,
    int? Level = null,
    string? At = null,
    string? SplitAt = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new SplitHandShapeStep(McpStepReads.Target(McpStepReads.Need(Arrangement, "arrangement")), Level,
            McpStepReads.Position(c.Grid, McpStepReads.Need(At, "at")), McpStepReads.Position(c.Grid, McpStepReads.Need(SplitAt, "splitAt")), c.Config());
}

/// <summary>The fields of <see cref="OperationStepOp.MergeHandShapes" /> and its planner.</summary>
internal sealed record MergeHandShapesStepArg(ArrangementRef? Arrangement = null, int? Level = null, string? At = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new MergeHandShapesStep(McpStepReads.Target(McpStepReads.Need(Arrangement, "arrangement")), Level, McpStepReads.Position(c.Grid, McpStepReads.Need(At, "at")), c.Config());
}

/// <summary>The fields of <see cref="OperationStepOp.RemoveHandShape" /> and its planner.</summary>
internal sealed record RemoveHandShapeStepArg(ArrangementRef? Arrangement = null, int? Level = null, string? At = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new RemoveHandShapeStep(McpStepReads.Target(McpStepReads.Need(Arrangement, "arrangement")), Level, McpStepReads.Position(c.Grid, McpStepReads.Need(At, "at")));
}

/// <summary>The fields of <see cref="OperationStepOp.GenerateGrip" /> and its planner.</summary>
internal sealed record GenerateGripStepArg(
    ArrangementRef? Arrangement = null,
    int? Level = null,
    int? FromMeasure = null,
    int? ToMeasure = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new GenerateGripStep(McpStepReads.Span(c.Grid, Arrangement, Level, FromMeasure, ToMeasure), c.Config());
}

/// <summary>The fields of <see cref="OperationStepOp.ArpeggioToGrip" /> and its planner.</summary>
internal sealed record ArpeggioToGripStepArg(
    ArrangementRef? Arrangement = null,
    int? Level = null,
    int? FromMeasure = null,
    int? ToMeasure = null,
    string? At = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new ArpeggioToGripStep(McpStepReads.SpanOrAt(c.Grid, Arrangement, Level, FromMeasure, ToMeasure, At), c.Config());
}
