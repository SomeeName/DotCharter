using DotCharter.Services.Editing.Proposals;
using DotCharter.Services.State;

namespace DotCharter.Mcp.Tools;

// The editor's range tools and selection keys as propose_steps steps, over a run of measures.

/// <summary>The fields of <see cref="OperationStepOp.Refret" /> and its planner.</summary>
internal sealed record RefretStepArg(
    ArrangementRef? Arrangement = null,
    int? Level = null,
    int? FromMeasure = null,
    int? ToMeasure = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new RefretStep(McpStepReads.Span(c.Grid, Arrangement, Level, FromMeasure, ToMeasure));
}

/// <summary>The fields of <see cref="OperationStepOp.DoubleTime" /> and its planner.</summary>
internal sealed record DoubleTimeStepArg(int? FromMeasure = null, int? ToMeasure = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new DoubleTimeStep(McpStepReads.MeasureStart(c.Grid, FromMeasure, ToMeasure), McpStepReads.MeasureEnd(c.Grid, FromMeasure, ToMeasure));
}

/// <summary>The fields of <see cref="OperationStepOp.HalfTime" /> and its planner.</summary>
internal sealed record HalfTimeStepArg(int? FromMeasure = null, int? ToMeasure = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new HalfTimeStep(McpStepReads.MeasureStart(c.Grid, FromMeasure, ToMeasure), McpStepReads.MeasureEnd(c.Grid, FromMeasure, ToMeasure));
}

/// <summary>The fields of <see cref="OperationStepOp.HandShapesFromLetRing" /> and its planner.</summary>
internal sealed record HandShapesFromLetRingStepArg(
    ArrangementRef? Arrangement = null,
    int? Level = null,
    int? FromMeasure = null,
    int? ToMeasure = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new HandShapesFromLetRingStep(McpStepReads.Span(c.Grid, Arrangement, Level, FromMeasure, ToMeasure), c.Config());
}

/// <summary>The fields of <see cref="OperationStepOp.ShiftNotes" /> and its planner.</summary>
internal sealed record ShiftNotesStepArg(
    ArrangementRef? Arrangement = null,
    int? Level = null,
    int? FromMeasure = null,
    int? ToMeasure = null,
    NoteShift? Shift = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new ShiftNotesStep(McpStepReads.Span(c.Grid, Arrangement, Level, FromMeasure, ToMeasure), McpStepReads.Need(Shift, "shift"), c.Config());
}

/// <summary>The fields of <see cref="OperationStepOp.NoteTechnique" /> and its planner.</summary>
internal sealed record NoteTechniqueStepArg(
    ArrangementRef? Arrangement = null,
    int? Level = null,
    int? FromMeasure = null,
    int? ToMeasure = null,
    NoteRangeTechnique? Technique = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new NoteTechniqueStep(McpStepReads.Span(c.Grid, Arrangement, Level, FromMeasure, ToMeasure), McpStepReads.Need(Technique, "technique"), c.Config());
}

/// <summary>The fields of <see cref="OperationStepOp.NudgeNotes" /> and its planner.</summary>
internal sealed record NudgeNotesStepArg(
    ArrangementRef? Arrangement = null,
    int? Level = null,
    int? FromMeasure = null,
    int? ToMeasure = null,
    double? Ms = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new NudgeNotesStep(McpStepReads.Span(c.Grid, Arrangement, Level, FromMeasure, ToMeasure), McpStepReads.WholeMs(McpStepReads.Need(Ms, "ms")), c.Config());
}

/// <summary>The fields of <see cref="OperationStepOp.PasteRange" /> and its planner.</summary>
internal sealed record PasteRangeStepArg(
    ArrangementRef? Arrangement = null,
    int? Level = null,
    int? FromMeasure = null,
    int? ToMeasure = null,
    string? At = null,
    PasteSpecialMode? Mode = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new PasteRangeStep(McpStepReads.Span(c.Grid, Arrangement, Level, FromMeasure, ToMeasure), McpStepReads.Position(c.Grid, McpStepReads.Need(At, "at")), Mode, c.Config());
}

/// <summary>The fields of <see cref="OperationStepOp.ApplyHandShapeTemplate" /> and its planner.</summary>
internal sealed record ApplyHandShapeTemplateStepArg(
    ArrangementRef? Arrangement = null,
    int? Level = null,
    int? FromMeasure = null,
    int? ToMeasure = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new ApplyHandShapeTemplateStep(McpStepReads.Span(c.Grid, Arrangement, Level, FromMeasure, ToMeasure));
}

/// <summary>The fields of <see cref="OperationStepOp.AcceptSuggestedHandShapes" /> and its planner.</summary>
internal sealed record AcceptSuggestedHandShapesStepArg(
    ArrangementRef? Arrangement = null,
    int? Level = null,
    int? FromMeasure = null,
    int? ToMeasure = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new AcceptSuggestedHandShapesStep(McpStepReads.Span(c.Grid, Arrangement, Level, FromMeasure, ToMeasure));
}

/// <summary>The fields of <see cref="OperationStepOp.NameChords" /> and its planner.</summary>
internal sealed record NameChordsStepArg(
    ArrangementRef? Arrangement = null,
    int? Level = null,
    int? FromMeasure = null,
    int? ToMeasure = null,
    string? At = null,
    string? Name = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new NameChordsStep(McpStepReads.SpanOrAt(c.Grid, Arrangement, Level, FromMeasure, ToMeasure, At), McpStepReads.Need(Name, "name"), c.Config());
}

/// <summary>The fields of <see cref="OperationStepOp.SlideInToSlide" /> and its planner.</summary>
internal sealed record SlideInToSlideStepArg(
    ArrangementRef? Arrangement = null,
    int? Level = null,
    int? FromMeasure = null,
    int? ToMeasure = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new SlideInToSlideStep(McpStepReads.Span(c.Grid, Arrangement, Level, FromMeasure, ToMeasure));
}
