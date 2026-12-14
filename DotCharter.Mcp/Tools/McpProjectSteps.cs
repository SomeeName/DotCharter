using DotCharter.Services.Editing.Proposals;

namespace DotCharter.Mcp.Tools;

// The project-level steps of propose_steps: annotations, bookmarks, ignored findings, arrangement settings, and adding and deleting an arrangement.

/// <summary>The fields of <see cref="OperationStepOp.AddAnnotation" /> and its planner.</summary>
internal sealed record AddAnnotationStepArg(string? At = null, double? Ms = null, string? Text = null, AnnotationKindArg? Kind = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new AddAnnotationStep(McpStepReads.Ms(c.Grid, At, Ms), McpStepReads.Need(Text, "text"),
            (ChartAnnotationKind)(Kind ?? AnnotationKindArg.Note));
}

/// <summary>The fields of <see cref="OperationStepOp.EditAnnotation" /> and its planner.</summary>
internal sealed record EditAnnotationStepArg(int? Annotation = null, string? Text = null, AnnotationKindArg? Kind = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new EditAnnotationStep(McpStepReads.Need(Annotation, "annotation"), Text, Kind is { } kind ? (ChartAnnotationKind)kind : null);
}

/// <summary>The fields of <see cref="OperationStepOp.ResolveAnnotation" /> and its planner.</summary>
internal sealed record ResolveAnnotationStepArg(int? Annotation = null, bool? Resolved = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new ResolveAnnotationStep(McpStepReads.Need(Annotation, "annotation"), Resolved ?? true);
}

/// <summary>The fields of <see cref="OperationStepOp.DeleteAnnotation" /> and its planner.</summary>
internal sealed record DeleteAnnotationStepArg(int? Annotation = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new DeleteAnnotationStep(McpStepReads.Need(Annotation, "annotation"));
}

/// <summary>The fields of <see cref="OperationStepOp.SetBookmark" /> and its planner.</summary>
internal sealed record SetBookmarkStepArg(int? Slot = null, string? At = null, double? Ms = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new SetBookmarkStep(McpStepReads.Need(Slot, "slot"), McpStepReads.Ms(c.Grid, At, Ms));
}

/// <summary>The fields of <see cref="OperationStepOp.ClearBookmark" /> and its planner.</summary>
internal sealed record ClearBookmarkStepArg(int? Slot = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new ClearBookmarkStep(McpStepReads.Need(Slot, "slot"));
}

/// <summary>The fields of <see cref="OperationStepOp.IgnoreFinding" /> and its planner.</summary>
internal sealed record IgnoreFindingStepArg(
    ArrangementRef? Arrangement = null,
    string? Code = null,
    string? At = null,
    double? Ms = null,
    int? Level = null,
    string? Reason = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new IgnoreFindingStep(McpStepReads.Target(McpStepReads.Need(Arrangement, "arrangement")),
            McpStepReads.Need(Code, "code"), McpStepReads.Ms(c.Grid, At, Ms), Level, c.Findings, Reason);
}

/// <summary>The fields of <see cref="OperationStepOp.UnignoreFinding" /> and its planner.</summary>
internal sealed record UnignoreFindingStepArg(
    ArrangementRef? Arrangement = null,
    string? Code = null,
    string? At = null,
    double? Ms = null,
    int? Level = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new UnignoreFindingStep(McpStepReads.Target(McpStepReads.Need(Arrangement, "arrangement")),
            McpStepReads.Need(Code, "code"), McpStepReads.Ms(c.Grid, At, Ms), Level, c.Findings);
}

/// <summary>The fields of <see cref="OperationStepOp.SetArrangementSettings" /> and its planner.</summary>
internal sealed record SetArrangementSettingsStepArg(
    ArrangementRef? Arrangement = null,
    string? Name = null,
    int[]? Tuning = null,
    int? Capo = null,
    double? CentOffset = null,
    ArrangementTypeArg? Type = null,
    ArrangementSubtypeArg? Subtype = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new SetArrangementSettingsStep(McpStepReads.Target(McpStepReads.Need(Arrangement, "arrangement")), McpStepReads.ArrangementSettings(Name, Type, Subtype, Capo, CentOffset, Tuning));
}

/// <summary>The fields of <see cref="OperationStepOp.AddArrangement" /> and its planner.</summary>
internal sealed record AddArrangementStepArg(
    string? Name = null,
    int[]? Tuning = null,
    int? Capo = null,
    double? CentOffset = null,
    ArrangementTypeArg? Type = null,
    ArrangementSubtypeArg? Subtype = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new AddArrangementStep(McpStepReads.ArrangementSettings(Name, Type, Subtype, Capo, CentOffset, Tuning));
}

/// <summary>The fields of <see cref="OperationStepOp.ConvertArrangementTuning" /> and its planner.</summary>
internal sealed record ConvertArrangementTuningStepArg(ArrangementRef? Arrangement = null, int[]? Tuning = null, string? Name = null)
    : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new ConvertArrangementTuningStep(McpStepReads.Target(McpStepReads.Need(Arrangement, "arrangement")), McpStepReads.Need(Tuning, "tuning"), Name);
}

/// <summary>The fields of <see cref="OperationStepOp.DeleteArrangement" /> and its planner.</summary>
internal sealed record DeleteArrangementStepArg(ArrangementRef? Arrangement = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new DeleteArrangementStep(McpStepReads.Target(McpStepReads.Need(Arrangement, "arrangement")));
}
