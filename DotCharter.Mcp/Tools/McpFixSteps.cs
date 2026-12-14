using DotCharter.Services.Editing.Proposals;
using DotCharter.Services.Export.DynamicDifficulty;

namespace DotCharter.Mcp.Tools;

// The fix and generator steps of propose_steps: Fix chart, export fixes, the Issues tab's fixes and the generators.

/// <summary>The fields of <see cref="OperationStepOp.FixChart" /> and its planner.</summary>
internal sealed record FixChartStepArg(FixChartGroupArg? Groups = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new FixChartStep(McpStepReads.Groups(McpStepReads.Need(Groups, "groups")), c.Config(), Math.Max(0, c.Chart.AudioLengthMs), c.Findings);
}

/// <summary>The fields of <see cref="OperationStepOp.ExportFix" /> and its planner.</summary>
internal sealed record ExportFixStepArg(ArrangementRef? Arrangement = null, ExportFixArg? Fix = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new ExportFixStep(McpStepReads.Target(McpStepReads.Need(Arrangement, "arrangement")), McpStepReads.Fix(McpStepReads.Need(Fix, "fix")));
}

/// <summary>The fields of <see cref="OperationStepOp.GenerateHandShapes" /> and its planner.</summary>
internal sealed record GenerateHandShapesStepArg(ArrangementRef? Arrangement = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new GenerateHandShapesStep(McpStepReads.Target(McpStepReads.Need(Arrangement, "arrangement")));
}

/// <summary>The fields of <see cref="OperationStepOp.GenerateFhp" /> and its planner.</summary>
internal sealed record GenerateFhpStepArg(ArrangementRef? Arrangement = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new GenerateFhpStep(McpStepReads.Target(McpStepReads.Need(Arrangement, "arrangement")));
}

/// <summary>The fields of <see cref="OperationStepOp.GenerateLevels" /> and its planner.</summary>
internal sealed record GenerateLevelsStepArg(ArrangementRef? Arrangement = null, int? Count = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new GenerateLevelsStep(McpStepReads.Target(McpStepReads.Need(Arrangement, "arrangement")), McpStepReads.Need(Count, "count"));
}

/// <summary>The fields of <see cref="OperationStepOp.FixFinding" /> and its planner.</summary>
internal sealed record FixFindingStepArg(
    ArrangementRef? Arrangement = null,
    string? Code = null,
    string? At = null,
    double? Ms = null,
    int? Level = null,
    bool? Alternative = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new FixFindingStep(McpStepReads.Target(McpStepReads.Need(Arrangement, "arrangement")), McpStepReads.Need(Code, "code"),
            McpStepReads.Ms(c.Grid, At, Ms), Level, Alternative ?? false, c.Findings);
}

/// <summary>The fields of <see cref="OperationStepOp.GenerateFingerings" /> and its planner.</summary>
internal sealed record GenerateFingeringsStepArg(ArrangementRef? Arrangement = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new GenerateFingeringsStep(McpStepReads.Target(McpStepReads.Need(Arrangement, "arrangement")), c.Config().ChordNamingStyle);
}

/// <summary>The fields of <see cref="OperationStepOp.GenerateFhpRange" /> and its planner.</summary>
internal sealed record GenerateFhpRangeStepArg(
    ArrangementRef? Arrangement = null,
    int? Level = null,
    int? FromMeasure = null,
    int? ToMeasure = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new GenerateFhpRangeStep(McpStepReads.Span(c.Grid, Arrangement, Level, FromMeasure, ToMeasure));
}

/// <summary>The fields of <see cref="OperationStepOp.DlcBuilderFixes" /> and its planner.</summary>
internal sealed record DlcBuilderFixesStepArg(ArrangementRef? Arrangement = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new DlcBuilderFixesStep(McpStepReads.Target(McpStepReads.Need(Arrangement, "arrangement")),
            DlcBuilderSteps.FromConfig(c.Config()) with { ApplyFixes = true }, Math.Max(0, c.Chart.AudioLengthMs));
}

/// <summary>The fields of <see cref="OperationStepOp.FixAll" /> and its planner.</summary>
internal sealed record FixAllStepArg(
    ArrangementRef? Arrangement = null,
    string? Code = null,
    int? FromMeasure = null,
    int? ToMeasure = null,
    string? Start = null,
    string? End = null,
    double? FromMs = null,
    double? ToMs = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        McpStepReads.FixAll(c, this);
}

/// <summary>The fields of <see cref="OperationStepOp.SuggestAnchors" /> and its planner.</summary>
internal sealed record SuggestAnchorsStepArg(
    ArrangementRef? Arrangement = null,
    int? Level = null,
    int? FromMeasure = null,
    int? ToMeasure = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new SuggestAnchorsStep(McpStepReads.Span(c.Grid, Arrangement, Level, FromMeasure, ToMeasure));
}
