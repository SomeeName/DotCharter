using DotCharter.Services.Editing.Proposals;

namespace DotCharter.Mcp.Tools;

// The chord content and Chord shapes panel steps of propose_steps; a template is named by id or by frets.

/// <summary>The fields of <see cref="OperationStepOp.SetChordFrets" /> and its planner.</summary>
internal sealed record SetChordFretsStepArg(
    ArrangementRef? Arrangement = null,
    int? Level = null,
    string? At = null,
    int[]? Frets = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new SetChordFretsStep(McpStepReads.Target(McpStepReads.Need(Arrangement, "arrangement")), Level,
            McpStepReads.Position(c.Grid, McpStepReads.Need(At, "at")), McpStepReads.Need(Frets, "frets"));
}

/// <summary>The fields of <see cref="OperationStepOp.RepeatPreviousChord" /> and its planner.</summary>
internal sealed record RepeatPreviousChordStepArg(ArrangementRef? Arrangement = null, int? Level = null, string? At = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new RepeatPreviousChordStep(McpStepReads.Target(McpStepReads.Need(Arrangement, "arrangement")), Level, McpStepReads.Position(c.Grid, McpStepReads.Need(At, "at")));
}

/// <summary>The fields of <see cref="OperationStepOp.AddChordTemplate" /> and its planner.</summary>
internal sealed record AddChordTemplateStepArg(
    ArrangementRef? Arrangement = null,
    string? Name = null,
    int[]? Frets = null,
    int[]? Fingers = null,
    bool? Arpeggio = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new AddChordTemplateStep(McpStepReads.Target(McpStepReads.Need(Arrangement, "arrangement")), Name,
            McpStepReads.Need(Frets, "frets"), Fingers, Arpeggio ?? false);
}

/// <summary>The fields of <see cref="OperationStepOp.EditChordTemplate" /> and its planner.</summary>
internal sealed record EditChordTemplateStepArg(
    ArrangementRef? Arrangement = null,
    int? TemplateId = null,
    string? TemplateFrets = null,
    string? Name = null,
    int[]? Frets = null,
    int[]? Fingers = null,
    bool? Arpeggio = null) : ChartStepArg, ITemplateFretsArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new EditChordTemplateStep(McpStepReads.Target(McpStepReads.Need(Arrangement, "arrangement")),
            McpTemplateRefs.Id(TemplateId, TemplateFrets, "templateId"), Name, Frets, Fingers, Arpeggio);
}

/// <summary>The fields of <see cref="OperationStepOp.ApplyChordTemplate" /> and its planner.</summary>
internal sealed record ApplyChordTemplateStepArg(
    ArrangementRef? Arrangement = null,
    int? Level = null,
    int? FromMeasure = null,
    int? ToMeasure = null,
    string? At = null,
    int? TemplateId = null,
    string? TemplateFrets = null,
    int? OnlyFromTemplateId = null,
    string? OnlyFromTemplateFrets = null) : ChartStepArg, ITemplateFretsArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new ApplyChordTemplateStep(McpStepReads.SpanOrAt(c.Grid, Arrangement, Level, FromMeasure, ToMeasure, At),
            McpTemplateRefs.Id(TemplateId, TemplateFrets, "templateId"),
            McpTemplateRefs.Optional(OnlyFromTemplateId, OnlyFromTemplateFrets, "onlyFromTemplateId"));
}

/// <summary>The fields of <see cref="OperationStepOp.MergeChordTemplate" /> and its planner.</summary>
internal sealed record MergeChordTemplateStepArg(
    ArrangementRef? Arrangement = null,
    int? FromTemplateId = null,
    string? FromTemplateFrets = null,
    int? IntoTemplateId = null,
    string? IntoTemplateFrets = null) : ChartStepArg, ITemplateFretsArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new MergeChordTemplateStep(McpStepReads.Target(McpStepReads.Need(Arrangement, "arrangement")),
            McpTemplateRefs.Id(FromTemplateId, FromTemplateFrets, "fromTemplateId"), McpTemplateRefs.Id(IntoTemplateId, IntoTemplateFrets, "intoTemplateId"));
}

/// <summary>The fields of <see cref="OperationStepOp.RemoveUnusedChordTemplates" /> and its planner.</summary>
internal sealed record RemoveUnusedChordTemplatesStepArg(ArrangementRef? Arrangement = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new RemoveUnusedChordTemplatesStep(McpStepReads.Target(McpStepReads.Need(Arrangement, "arrangement")));
}

/// <summary>The fields of <see cref="OperationStepOp.DeleteChordTemplate" /> and its planner.</summary>
internal sealed record DeleteChordTemplateStepArg(
    ArrangementRef? Arrangement = null,
    int? TemplateId = null,
    string? TemplateFrets = null) : ChartStepArg, ITemplateFretsArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new DeleteChordTemplateStep(McpStepReads.Target(McpStepReads.Need(Arrangement, "arrangement")), McpTemplateRefs.Id(TemplateId, TemplateFrets, "templateId"));
}

/// <summary>The fields of <see cref="OperationStepOp.SplitChordTemplate" /> and its planner.</summary>
internal sealed record SplitChordTemplateStepArg(
    ArrangementRef? Arrangement = null,
    int? Level = null,
    int? FromMeasure = null,
    int? ToMeasure = null,
    string? At = null,
    string[]? Positions = null,
    int? TemplateId = null,
    string? TemplateFrets = null) : ChartStepArg, ITemplateFretsArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        McpStepReads.SplitTemplate(c.Grid, this);
}

/// <summary>The fields of <see cref="OperationStepOp.SetChordTemplatePinned" /> and its planner.</summary>
internal sealed record SetChordTemplatePinnedStepArg(
    ArrangementRef? Arrangement = null,
    int? TemplateId = null,
    string? TemplateFrets = null,
    bool? On = null) : ChartStepArg, ITemplateFretsArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new SetChordTemplatePinnedStep(McpStepReads.Target(McpStepReads.Need(Arrangement, "arrangement")), McpTemplateRefs.Id(TemplateId, TemplateFrets, "templateId"), McpStepReads.Need(On, "on"));
}

/// <summary>The fields of <see cref="OperationStepOp.ApplySuggestedChordName" /> and its planner.</summary>
internal sealed record ApplySuggestedChordNameStepArg(
    ArrangementRef? Arrangement = null,
    int? TemplateId = null,
    string? TemplateFrets = null,
    string? Name = null) : ChartStepArg, ITemplateFretsArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new ApplySuggestedChordNameStep(McpStepReads.Target(McpStepReads.Need(Arrangement, "arrangement")),
            McpTemplateRefs.Id(TemplateId, TemplateFrets, "templateId"), Name, c.Config().ChordNamingStyle);
}

/// <summary>The fields of <see cref="OperationStepOp.ApplyContainingShape" /> and its planner.</summary>
internal sealed record ApplyContainingShapeStepArg(
    ArrangementRef? Arrangement = null,
    int? Level = null,
    int? FromMeasure = null,
    int? ToMeasure = null,
    string? At = null,
    int? TemplateId = null,
    string? TemplateFrets = null,
    int? IntoTemplateId = null,
    string? IntoTemplateFrets = null) : ChartStepArg, ITemplateFretsArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new ApplyContainingShapeStep(McpStepReads.SpanOrAt(c.Grid, Arrangement, Level, FromMeasure, ToMeasure, At),
            McpTemplateRefs.Id(TemplateId, TemplateFrets, "templateId"), McpTemplateRefs.Id(IntoTemplateId, IntoTemplateFrets, "intoTemplateId"));
}
