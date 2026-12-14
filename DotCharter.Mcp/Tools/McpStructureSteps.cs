using DotCharter.Services.Editing.Proposals;

namespace DotCharter.Mcp.Tools;

// The structure, anchor and tone-list steps of propose_steps: a phrase or section added or removed, one FHP anchor set, moved, removed or resized, and an arrangement's tone list.

/// <summary>The fields of <see cref="OperationStepOp.AddPhrase" /> and its planner.</summary>
internal sealed record AddPhraseStepArg(
    ArrangementRef? Arrangement = null,
    string? At = null,
    string? Name = null,
    bool? SplitHandShapesAtMarkers = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new AddPhraseStep(McpStepReads.Target(McpStepReads.Need(Arrangement, "arrangement")), McpStepReads.Position(c.Grid, McpStepReads.Need(At, "at")), McpStepReads.Need(Name, "name"))
        {
            SplitHandShapes = SplitHandShapesAtMarkers == true ? c.Config() : null
        };
}

/// <summary>The fields of <see cref="OperationStepOp.RemovePhrase" /> and its planner.</summary>
internal sealed record RemovePhraseStepArg(ArrangementRef? Arrangement = null, string? At = null, string? Name = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new RemovePhraseStep(McpStepReads.Target(McpStepReads.Need(Arrangement, "arrangement")), McpStepReads.Position(c.Grid, McpStepReads.Need(At, "at")), Name ?? "");
}

/// <summary>The fields of <see cref="OperationStepOp.AddSection" /> and its planner.</summary>
internal sealed record AddSectionStepArg(ArrangementRef? Arrangement = null, string? At = null, string? Name = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new AddSectionStep(McpStepReads.Target(McpStepReads.Need(Arrangement, "arrangement")), McpStepReads.Position(c.Grid, McpStepReads.Need(At, "at")), McpStepReads.Need(Name, "name"));
}

/// <summary>The fields of <see cref="OperationStepOp.RemoveSection" /> and its planner.</summary>
internal sealed record RemoveSectionStepArg(ArrangementRef? Arrangement = null, string? At = null, string? Name = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new RemoveSectionStep(McpStepReads.Target(McpStepReads.Need(Arrangement, "arrangement")), McpStepReads.Position(c.Grid, McpStepReads.Need(At, "at")), Name ?? "");
}

/// <summary>The fields of <see cref="OperationStepOp.SetAnchor" /> and its planner.</summary>
internal sealed record SetAnchorStepArg(
    ArrangementRef? Arrangement = null,
    int? Level = null,
    string? At = null,
    int? Fret = null,
    int? Width = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new SetAnchorStep(McpStepReads.Target(McpStepReads.Need(Arrangement, "arrangement")), Level, McpStepReads.Position(c.Grid, McpStepReads.Need(At, "at")), McpStepReads.Need(Fret, "fret"), Width);
}

/// <summary>The fields of <see cref="OperationStepOp.MoveAnchor" /> and its planner.</summary>
internal sealed record MoveAnchorStepArg(
    ArrangementRef? Arrangement = null,
    int? Level = null,
    string? At = null,
    string? MoveTo = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new MoveAnchorStep(McpStepReads.Target(McpStepReads.Need(Arrangement, "arrangement")), Level, McpStepReads.Position(c.Grid, McpStepReads.Need(At, "at")), McpStepReads.Position(c.Grid, McpStepReads.Need(MoveTo, "moveTo")));
}

/// <summary>The fields of <see cref="OperationStepOp.RemoveAnchor" /> and its planner.</summary>
internal sealed record RemoveAnchorStepArg(ArrangementRef? Arrangement = null, int? Level = null, string? At = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new RemoveAnchorStep(McpStepReads.Target(McpStepReads.Need(Arrangement, "arrangement")), Level, McpStepReads.Position(c.Grid, McpStepReads.Need(At, "at")));
}

/// <summary>The fields of <see cref="OperationStepOp.SetAnchorWidth" /> and its planner.</summary>
internal sealed record SetAnchorWidthStepArg(
    ArrangementRef? Arrangement = null,
    int? Level = null,
    string? At = null,
    int? Width = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new SetAnchorWidthStep(McpStepReads.Target(McpStepReads.Need(Arrangement, "arrangement")), Level, McpStepReads.Position(c.Grid, McpStepReads.Need(At, "at")), McpStepReads.Need(Width, "width"));
}

/// <summary>The fields of <see cref="OperationStepOp.SetArrangementTones" /> and its planner.</summary>
internal sealed record SetArrangementTonesStepArg(ArrangementRef? Arrangement = null, string[]? Tones = null, string? Default = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new SetArrangementTonesStep(McpStepReads.Target(McpStepReads.Need(Arrangement, "arrangement")), Default, Tones);
}

/// <summary>The fields of <see cref="OperationStepOp.SetStructure" /> and its planner.</summary>
internal sealed record SetStructureStepArg(
    ArrangementRef? Arrangement = null,
    StructureRowArg[]? Rows = null,
    bool? Replace = null,
    bool? SplitHandShapesAtMarkers = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new SetStructureStep(McpStepReads.Target(McpStepReads.Need(Arrangement, "arrangement")),
            [.. McpStepReads.Need(Rows, "rows").Select(r => new StructureRow(McpStepReads.Position(c.Grid, r.At), r.Name, r.PhraseOnly == true))], Replace == true)
        {
            SplitHandShapes = SplitHandShapesAtMarkers == true ? c.Config() : null
        };
}
