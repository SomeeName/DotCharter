using DotCharter.Services.Editing.Proposals;

namespace DotCharter.Mcp.Tools;

// The whole-song steps of propose_steps: copy structure or edits, move the grid, add measures or silence, set a tempo.

/// <summary>The fields of <see cref="OperationStepOp.CopyStructure" /> and its planner.</summary>
internal sealed record CopyStructureStepArg(
    ArrangementRef? From = null,
    ArrangementRef? To = null,
    bool? EmptyPhrasesNoguitar = null,
    bool? RestateAnchors = null,
    bool? FitToTarget = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new CopyStructureStep(McpStepReads.Target(McpStepReads.Need(From, "from")), McpStepReads.Target(McpStepReads.Need(To, "to")))
        {
            EmptyPhrasesNoguitar = EmptyPhrasesNoguitar == true, RestateAnchors = RestateAnchors == true, FitToTarget = FitToTarget == true,
            SplitHandShapes = FitToTarget == true ? c.Config() : null
        };
}

/// <summary>The fields of <see cref="OperationStepOp.MoveGrid" /> and its planner.</summary>
internal sealed record MoveGridStepArg(double? OffsetMs = null, double? FirstMeasureAtMs = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new MoveBeatGridStep(OffsetMs, FirstMeasureAtMs);
}

/// <summary>The fields of <see cref="OperationStepOp.AddMeasures" /> and its planner.</summary>
internal sealed record AddMeasuresStepArg(int? Count = null, bool? AtStart = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new AddMeasuresStep(McpStepReads.Need(Count, "count"), McpStepReads.Need(AtStart, "atStart"));
}

/// <summary>The fields of <see cref="OperationStepOp.SetTempo" /> and its planner.</summary>
internal sealed record SetTempoStepArg(int? FromMeasure = null, int? ToMeasure = null, double? Bpm = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new SetMeasureTempoStep(McpStepReads.Need(FromMeasure, "fromMeasure"),
            McpStepReads.Need(ToMeasure, "toMeasure"), McpStepReads.Need(Bpm, "bpm"));
}

/// <summary>The fields of <see cref="OperationStepOp.AddSilence" /> and its planner.</summary>
internal sealed record AddSilenceStepArg(double? Seconds = null, bool? AtStart = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new AddSilenceStep(McpStepReads.Need(Seconds, "seconds"), McpStepReads.Need(AtStart, "atStart"));
}

/// <summary>The fields of <see cref="OperationStepOp.CopyEdits" /> and its planner.</summary>
internal sealed record CopyEditsStepArg(
    ArrangementRef? From = null,
    ArrangementRef? To = null,
    CopyEditsFeature[]? Features = null,
    int? FromMeasure = null,
    int? ToMeasure = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new CopyEditsStep(McpStepReads.Target(McpStepReads.Need(From, "from")), McpStepReads.Target(McpStepReads.Need(To, "to")),
            CopyEditsFeatures.Of(Features), FromMeasure, ToMeasure);
}
