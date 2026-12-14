using DotCharter.Services.Editing.Proposals;

namespace DotCharter.Mcp.Tools;

// The tone-change steps of propose_steps; a tone change is named by index or by position, placed at a position or a time.

/// <summary>The fields of <see cref="OperationStepOp.SetToneChangeTone" /> and its planner.</summary>
internal sealed record SetToneChangeToneStepArg(
    ArrangementRef? Arrangement = null,
    int[]? Changes = null,
    string[]? Positions = null,
    string? Tone = null,
    bool? Declare = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new SetToneChangeToneStep(McpStepReads.Target(McpStepReads.Need(Arrangement, "arrangement")),
            McpStepReads.Picks(c.Grid, Changes, Positions), McpStepReads.Need(Tone, "tone"), Declare ?? false);
}

/// <summary>The fields of <see cref="OperationStepOp.AddToneChange" /> and its planner.</summary>
internal sealed record AddToneChangeStepArg(
    ArrangementRef? Arrangement = null,
    string? At = null,
    double? Ms = null,
    string? Tone = null,
    bool? Declare = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new AddToneChangeStep(McpStepReads.Target(McpStepReads.Need(Arrangement, "arrangement")), McpStepReads.Place(c.Grid, At, Ms),
            McpStepReads.Need(Tone, "tone"), Declare ?? false, c.Chart.AudioLengthMs);
}

/// <summary>The fields of <see cref="OperationStepOp.MoveToneChange" /> and its planner.</summary>
internal sealed record MoveToneChangeStepArg(
    ArrangementRef? Arrangement = null,
    int[]? Changes = null,
    string[]? Positions = null,
    string? At = null,
    double? Ms = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new MoveToneChangeStep(McpStepReads.Target(McpStepReads.Need(Arrangement, "arrangement")),
            McpStepReads.Picks(c.Grid, Changes, Positions) is [var one] ? one : throw new McpToolException("moveToneChange names exactly one tone change"), McpStepReads.Place(c.Grid, At, Ms),
            c.Chart.AudioLengthMs);
}

/// <summary>The fields of <see cref="OperationStepOp.RemoveToneChange" /> and its planner.</summary>
internal sealed record RemoveToneChangeStepArg(ArrangementRef? Arrangement = null, int[]? Changes = null, string[]? Positions = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new RemoveToneChangesStep(McpStepReads.Target(McpStepReads.Need(Arrangement, "arrangement")), McpStepReads.Picks(c.Grid, Changes, Positions));
}

/// <summary>The fields of <see cref="OperationStepOp.ReplaceToneInArrangement" /> and its planner.</summary>
internal sealed record ReplaceToneInArrangementStepArg(
    ArrangementRef? Arrangement = null,
    string? FromTone = null,
    string? Tone = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new ReplaceToneInArrangementStep(McpStepReads.Target(McpStepReads.Need(Arrangement, "arrangement")),
            McpStepReads.Need(FromTone, "fromTone"), McpStepReads.Need(Tone, "tone"));
}
