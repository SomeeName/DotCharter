using DotCharter.Services.Editing.Proposals;

namespace DotCharter.Mcp.Tools;

// The beat, level and tempo map tool steps of propose_steps; beats are named by measure and beat as get_beats lists them.

/// <summary>The fields of <see cref="OperationStepOp.MoveBeat" /> and its planner.</summary>
internal sealed record MoveBeatStepArg(int? Measure = null, int? Beat = null, double? ToMs = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new MoveBeatStep(McpStepReads.BeatIndex(c.Grid, Measure, Beat), McpStepReads.Need(ToMs, "toMs"), c.Config());
}

/// <summary>The fields of <see cref="OperationStepOp.SetBeat" /> and its planner.</summary>
internal sealed record SetBeatStepArg(
    int? Measure = null,
    int? Beat = null,
    double? Bpm = null,
    int? BeatsInMeasure = null,
    int? NoteDenominator = null,
    bool? Anchor = null,
    bool? Progressive = null,
    bool? KeepLaterBeats = null,
    bool? DeleteTempoPoint = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new SetBeatStep(McpStepReads.BeatIndex(c.Grid, Measure, Beat), Bpm, BeatsInMeasure, NoteDenominator,
            Anchor, c.Config(), Progressive, KeepLaterBeats == true, DeleteTempoPoint == true);
}

/// <summary>The fields of <see cref="OperationStepOp.TempoRamp" /> and its planner.</summary>
internal sealed record TempoRampStepArg(string? Start = null, string? End = null, double? Bpm = null, double? StartBpm = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new TempoRampStep(McpStepReads.OnBeat(c.Grid, McpStepReads.Need(Start, "start")),
            McpStepReads.OnBeat(c.Grid, McpStepReads.Need(End, "end")), McpStepReads.Need(Bpm, "bpm"), c.Config(), StartBpm);
}

/// <summary>The fields of <see cref="OperationStepOp.Fermata" /> and its planner.</summary>
internal sealed record FermataStepArg(
    int? Measure = null,
    int? Beat = null,
    double? Ms = null,
    double? Factor = null,
    bool? KeepLaterBeats = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new FermataStep(McpStepReads.BeatIndex(c.Grid, Measure, Beat), Ms, Factor, KeepLaterBeats ?? false,
            c.Config());
}

/// <summary>The fields of <see cref="OperationStepOp.AnchorMeasures" /> and its planner.</summary>
internal sealed record AnchorMeasuresStepArg(int? FromMeasure = null, int? ToMeasure = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new AnchorMeasuresStep(FromMeasure, ToMeasure);
}

/// <summary>The fields of <see cref="OperationStepOp.ClearAnchors" /> and its planner.</summary>
internal sealed record ClearAnchorsStepArg(int? FromMeasure = null, int? ToMeasure = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new ClearAnchorsStep(FromMeasure, ToMeasure);
}

/// <summary>The fields of <see cref="OperationStepOp.InsertBeat" /> and its planner.</summary>
internal sealed record InsertBeatStepArg(int? Measure = null, int? Beat = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new InsertBeatStep(McpStepReads.BeatIndex(c.Grid, Measure, Beat));
}

/// <summary>The fields of <see cref="OperationStepOp.RemoveBeat" /> and its planner.</summary>
internal sealed record RemoveBeatStepArg(int? Measure = null, int? Beat = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new RemoveBeatStep(McpStepReads.BeatIndex(c.Grid, Measure, Beat));
}

/// <summary>The fields of <see cref="OperationStepOp.InsertMeasures" /> and its planner.</summary>
internal sealed record InsertMeasuresStepArg(int? Measure = null, int? Count = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new InsertMeasuresStep(McpStepReads.Need(Measure, "measure"), McpStepReads.Need(Count, "count"));
}

/// <summary>The fields of <see cref="OperationStepOp.RemoveMeasures" /> and its planner.</summary>
internal sealed record RemoveMeasuresStepArg(int? FromMeasure = null, int? ToMeasure = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new RemoveMeasuresStep(McpStepReads.Need(FromMeasure, "fromMeasure"), McpStepReads.Need(ToMeasure, "toMeasure"));
}

/// <summary>The fields of <see cref="OperationStepOp.SquashLevels" /> and its planner.</summary>
internal sealed record SquashLevelsStepArg(ArrangementRef? Arrangement = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new SquashLevelsStep(McpStepReads.Target(McpStepReads.Need(Arrangement, "arrangement")));
}

/// <summary>The fields of <see cref="OperationStepOp.CopyLevel" /> and its planner.</summary>
internal sealed record CopyLevelStepArg(ArrangementRef? Arrangement = null, int? FromLevel = null, int? ToLevel = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new CopyLevelStep(McpStepReads.Target(McpStepReads.Need(Arrangement, "arrangement")),
            McpStepReads.Need(FromLevel, "fromLevel"), McpStepReads.Need(ToLevel, "toLevel"));
}

/// <summary>The fields of <see cref="OperationStepOp.AlignBeatGrid" /> and its planner.</summary>
internal sealed record AlignBeatGridStepArg(double? OffsetMs = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new AlignBeatGridStep(OffsetMs);
}

/// <summary>The fields of <see cref="OperationStepOp.ApplyBpmEstimate" /> and its planner.</summary>
internal sealed record ApplyBpmEstimateStepArg(double? Bpm = null, double? FromMs = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new ApplyBpmEstimateStep(McpStepReads.Need(Bpm, "bpm"), FromMs ?? 0, c.Config());
}

/// <summary>The fields of <see cref="OperationStepOp.AlignToRecording" /> and its planner.</summary>
internal sealed record AlignToRecordingStepArg(string? Alignment = null, int[]? Sections = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new AlignToRecordingStep(c.Tempo.Alignment(McpStepReads.Need(Alignment, "alignment")), Sections, c.Config());
}

/// <summary>The fields of <see cref="OperationStepOp.LockBeatMap" /> and its planner.</summary>
internal sealed record LockBeatMapStepArg(bool? Locked = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new LockBeatMapStep(McpStepReads.Need(Locked, "locked"));
}

/// <summary>The fields of <see cref="OperationStepOp.SetDefaultStartSilence" /> and its planner.</summary>
internal sealed record SetDefaultStartSilenceStepArg(double? Seconds = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new SetDefaultStartSilenceStep(McpStepReads.Need(Seconds, "seconds"), c.Tempo.Settings);
}
