using DotCharter.Services.Editing.Proposals;

namespace DotCharter.Mcp.Tools;

// The event and note-edit steps of propose_steps; positions are grid spellings.

/// <summary>The fields of <see cref="OperationStepOp.AddEvent" /> and its planner.</summary>
internal sealed record AddEventStepArg(ArrangementRef? Arrangement = null, string? At = null, string[]? Events = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new AddEventStep(McpStepReads.Target(McpStepReads.Need(Arrangement, "arrangement")), McpStepReads.GridAt(c.Grid, At, "at"), [.. McpStepReads.Need(Events, "events")]);
}

/// <summary>The fields of <see cref="OperationStepOp.EditEvent" /> and its planner.</summary>
internal sealed record EditEventStepArg(ArrangementRef? Arrangement = null, string? At = null, string[]? Events = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new EditEventStep(McpStepReads.Target(McpStepReads.Need(Arrangement, "arrangement")), McpStepReads.GridAt(c.Grid, At, "at"), [.. McpStepReads.Need(Events, "events")]);
}

/// <summary>The fields of <see cref="OperationStepOp.MoveEvent" /> and its planner.</summary>
internal sealed record MoveEventStepArg(ArrangementRef? Arrangement = null, string? At = null, string? MoveTo = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new MoveEventStep(McpStepReads.Target(McpStepReads.Need(Arrangement, "arrangement")), McpStepReads.GridAt(c.Grid, At, "at"), McpStepReads.GridAt(c.Grid, MoveTo, "moveTo"));
}

/// <summary>The fields of <see cref="OperationStepOp.RemoveEvent" /> and its planner.</summary>
internal sealed record RemoveEventStepArg(ArrangementRef? Arrangement = null, string? At = null, string[]? Events = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new RemoveEventStep(McpStepReads.Target(McpStepReads.Need(Arrangement, "arrangement")), McpStepReads.GridAt(c.Grid, At, "at"), Events is { } named ? [.. named] : null);
}

/// <summary>The fields of <see cref="OperationStepOp.Notes" /> and its planner.</summary>
internal sealed record NotesStepArg(ArrangementRef? Arrangement = null, int? Level = null, NoteEditArg[]? Edits = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new NotesStep(McpStepReads.Target(McpStepReads.Need(Arrangement, "arrangement")), Level,
            [.. McpStepReads.Need(Edits, "edits").Select(e => McpStepReads.Edit(c.Grid, e))], c.Config());
}
