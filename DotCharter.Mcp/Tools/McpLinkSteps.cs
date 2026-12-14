using DotCharter.Services.Editing.Proposals;

namespace DotCharter.Mcp.Tools;

// The link steps of propose_steps: link runs that play the same, add to, split, rename or leave a link group.

/// <summary>The fields of <see cref="OperationStepOp.CreateLink" /> and its planner.</summary>
internal sealed record CreateLinkStepArg(LinkRunArg[]? Runs = null, string? Name = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new CreateLinkStep(McpStepReads.Runs(c.Grid, Runs), Name, c.LinkRule());
}

/// <summary>The fields of <see cref="OperationStepOp.LinkAll" /> and its planner.</summary>
internal sealed record LinkAllStepArg(ArrangementRef[]? Arrangements = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new LinkAllStep([.. McpStepReads.Need(Arrangements, "arrangements").Select(McpStepReads.Target)], c.LinkRule());
}

/// <summary>The fields of <see cref="OperationStepOp.AddLinkPlacement" /> and its planner.</summary>
internal sealed record AddLinkPlacementStepArg(string? Group = null, string? GroupId = null, LinkRunArg[]? Runs = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new AddLinkPlacementStep(McpStepReads.Group(GroupId, Group), McpStepReads.Runs(c.Grid, Runs));
}

/// <summary>The fields of <see cref="OperationStepOp.Unlink" /> and its planner.</summary>
internal sealed record UnlinkStepArg(string? Group = null, string? GroupId = null, LinkRunArg[]? Runs = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new UnlinkStep(McpStepReads.Group(GroupId, Group), McpStepReads.Runs(c.Grid, Runs));
}

/// <summary>The fields of <see cref="OperationStepOp.SplitLinkGroup" /> and its planner.</summary>
internal sealed record SplitLinkGroupStepArg(string? Group = null, string? GroupId = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new SplitLinkGroupStep(McpStepReads.Group(GroupId, Group));
}

/// <summary>The fields of <see cref="OperationStepOp.RenameLinkGroup" /> and its planner.</summary>
internal sealed record RenameLinkGroupStepArg(string? Group = null, string? GroupId = null, string? Name = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new RenameLinkGroupStep(McpStepReads.Group(GroupId, Group), McpStepReads.Need(Name, "name"));
}

/// <summary>The fields of <see cref="OperationStepOp.UnlinkAll" /> and its planner.</summary>
internal sealed record UnlinkAllStepArg(ArrangementRef[]? Arrangements = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new UnlinkAllStep(Arrangements is null ? null : [.. Arrangements.Select(McpStepReads.Target)]);
}

/// <summary>The fields of <see cref="OperationStepOp.CopyToNearRepeats" /> and its planner.</summary>
internal sealed record CopyToNearRepeatsStepArg(ArrangementRef? Arrangement = null, int? FromMeasure = null, bool? EditedNotesOnly = null,
    bool? Link = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c)
    {
        var measure = McpStepReads.Need(FromMeasure, "fromMeasure");
        if (measure < 1 || measure > c.Grid.MeasureCount)
            throw new McpToolException($"measure {measure} is not on the grid (1 to {c.Grid.MeasureCount})");
        return new CopyToNearRepeatsStep(McpStepReads.Target(McpStepReads.Need(Arrangement, "arrangement")),
            new FractionalPosition(c.Grid.MeasureStartBeat(measure)), EditedNotesOnly == true, Link == true, c.LinkRule());
    }
}
