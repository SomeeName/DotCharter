namespace DotCharter.Services.Editing.Proposals;

/// <summary>
///     One step of a held or stale chart-steps proposal, checked against the chart as it is now: its number (1-based), op,
///     the spans it works on (empty for a step on the whole project), the parts of the chart that changed there and, when
///     the step does not fit any more, why.
/// </summary>
public sealed record ChartStepConflict(int Step, string Op, IReadOnlyList<ChartOperationSpan> Spans, IReadOnlyList<string> Changed, string? Reason)
{
    /// <summary>True when nothing the step reads or writes changed since the proposal was checked.</summary>
    public bool StillFits => Reason is null;
}

/// <summary>
///     Which steps of a chart-steps proposal do not fit the chart now and what changed at their spot, from each step's own
///     footprint (<see cref="HeldChartOperations.StepFootprints" />). A proposal turns stale as a whole when any step's
///     spot changed; this names those steps, so the rest can be proposed again without reading the chart anew.
/// </summary>
public static class ChartProposalConflicts
{
    /// <summary>The reason for a step on the whole project once the project changed.</summary>
    public const string WholeProject = "it works on the whole project, and the project changed since it was checked";

    /// <summary>The reason for a step whose arrangement was deleted or renamed.</summary>
    public const string ArrangementGone = "an arrangement it works on is gone";

    /// <summary>The changed part named for a step on the whole project.</summary>
    public const string ProjectPart = "project";

    /// <summary>Each step of <paramref name="operations" />, in order, checked against <paramref name="project" />.</summary>
    public static IReadOnlyList<ChartStepConflict> Of(HeldChartOperations operations, ChartProject project)
    {
        ArgumentNullException.ThrowIfNull(operations);
        ArgumentNullException.ThrowIfNull(project);
        var current = project.GetRevision() == operations.ProjectRevision;
        var footprints = operations.StepFootprints;
        return
        [
            .. operations.Steps.Select((step, i) =>
                Check(i + 1, step, footprints is not null && i < footprints.Count ? footprints[i] : null, current, project))
        ];
    }

    /// <summary>The steps of <paramref name="operations" /> that still fit, in order.</summary>
    public static IReadOnlyList<ChartOperationStep> StillFitting(HeldChartOperations operations, IReadOnlyList<ChartStepConflict> conflicts) =>
        [.. operations.Steps.Where((_, i) => i < conflicts.Count && conflicts[i].StillFits)];

    private static ChartStepConflict Check(int number, ChartOperationStep step, ChartStepFootprint? footprint, bool current, ChartProject project)
    {
        if (footprint is null) return new(number, step.Op, [], current ? [] : [ProjectPart], current ? null : WholeProject);
        if (current) return new(number, step.Op, footprint.Spans, [], null);
        if (footprint.Changed(project) is not { } changed) return new(number, step.Op, footprint.Spans, [], ArrangementGone);
        return new(number, step.Op, footprint.Spans, changed,
            changed.Count == 0 ? null : "the chart changed where it works: " + string.Join(", ", changed));
    }
}
