using DotCharter.Services.Editing.Quality;

namespace DotCharter.Services.Editing.Proposals;

/// <summary>How a partly accepted chart-steps proposal ended: the steps that went in and the ones left out, each with the charter's note.</summary>
public sealed record ChartPartialAccept(IReadOnlyList<int> Landed, IReadOnlyList<ChartDroppedStep> Dropped);

/// <summary>A step the charter did not accept: its 1-based number, its name and the one-line note, when one was given.</summary>
public sealed record ChartDroppedStep(int Step, string Op, string? Note);

/// <summary>What <see cref="ChartProposalHost.ApplySelected" /> did: how the apply ended and, when it was refused, why.</summary>
public sealed record ChartProposalPartialResult(ChartProposalApplyResult Result, string? Refusal = null);

/// <summary>
///     Checks the ticked steps of a chart-steps proposal on their own: they are planned and run on a copy with the
///     chart findings read before and after, like the whole proposal is. A ticked step that cannot run without an unticked one
///     is refused with both steps named, never written half-way.
/// </summary>
internal static class ChartPartialPlanner
{
    /// <summary>The ticked steps in their own order; null with the reason when they cannot go in without the others.</summary>
    public static IReadOnlyList<ChartOperationStep>? Check(ChartProject project, IReadOnlyList<ChartOperationStep> all, IReadOnlyList<int> kept,
        ChartOperationRegistry registry, ChartQualityReporter reporter, Func<QualityFinding, string>? findingText, out string? refusal)
    {
        refusal = null;
        var subset = kept.Select(i => all[i - 1]).ToList();
        if (ChartOperationGate.Check(project, subset, registry, reporter, out var rejections, findingText) is not null) return subset;
        var first = rejections.FirstOrDefault();
        if (first?.Step is not { } at || at < 1 || at > subset.Count)
        {
            refusal = $"the ticked steps cannot go in without the others: {first?.Reason ?? "they change nothing"}";
            return null;
        }

        var failing = kept[at - 1];
        var inner = Inner(first.Reason);
        refusal = Culprit(project, all, kept, failing, registry) is { } needed
            ? $"step {failing} ({all[failing - 1].Op}) needs step {needed} ({all[needed - 1].Op}), which is not ticked: tick both or neither ({inner})"
            : $"step {failing} ({all[failing - 1].Op}) cannot run without the steps that are not ticked: {inner}";
        return null;
    }

    // The first unticked step before the failing one that, ticked as well, lets the failing one plan; null when none does.
    private static int? Culprit(ChartProject project, IReadOnlyList<ChartOperationStep> all, IReadOnlyList<int> kept, int failing,
        ChartOperationRegistry registry)
    {
        for (var candidate = 1; candidate < failing; candidate++)
        {
            if (kept.Contains(candidate)) continue;
            var with = kept.Append(candidate).Order().ToList();
            var rejections = new List<ChartProposalRejection>();
            registry.PlanAll(project, with.Select(i => all[i - 1]).ToList(), rejections);
            if (rejections.All(r => r.Step is not { } step || with[step - 1] != failing)) return candidate;
        }

        return null;
    }

    // "step 2 (op): the reason" -> "the reason".
    private static string Inner(string reason)
    {
        var cut = reason.IndexOf("): ", StringComparison.Ordinal);
        return cut >= 0 && reason.StartsWith("step ", StringComparison.Ordinal) ? reason[(cut + 3)..] : reason;
    }
}
