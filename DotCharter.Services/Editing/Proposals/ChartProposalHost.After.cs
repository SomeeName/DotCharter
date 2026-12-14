namespace DotCharter.Services.Editing.Proposals;

/// <summary>A held proposal's chart before and after: two copies of the project; the live chart is never touched.</summary>
public sealed record ChartProposalAfter(ChartProject Before, ChartProject After);

public sealed partial class ChartProposalHost
{
    /// <summary>
    ///     The chart as it stands for a held chart proposal <paramref name="id" /> (with the proposals it builds on already
    ///     in, as Apply would write them) and the same chart after the proposal ran, both on copies of
    ///     <paramref name="project" />. Steps that write outside the chart write nothing while it runs. Null when no such
    ///     chart proposal is held, it is a tone proposal, or it cannot run on the chart any more. Any other failure (a
    ///     bug in a step's planner) is logged and thrown as an <see cref="InvalidOperationException" /> with the reason.
    /// </summary>
    public ChartProposalAfter? BuildAfter(ChartProject project, string id)
    {
        ArgumentNullException.ThrowIfNull(project);
        if (Find(id) is not { Status: ChartProposalStatus.Held, Tone: null } item || item.Kind.IsProjectTone()) return null;
        try
        {
            var before = BasisOf(project, item.BaseId, item.Source, out _) ?? ChartProjectCloner.Clone(project, retainIdentities: true);
            var after = ChartProjectCloner.Clone(before, retainIdentities: true);
            using var trial = PlanTrial.Enter();
            var action = Build(item, after, out _);
            if (action is null) return null;
            action.Execute();
            return new ChartProposalAfter(before, after);
        }
        catch (Exception ex) when (IsStaleChart(ex))
        {
            return null;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            throw new InvalidOperationException(Fault("the proposal's after picture", item.Kind, item.Operations?.Steps, ex), ex);
        }
    }

    // What a step throws when the chart it plans on lacks what the proposal names (a measure, a sound, a level
    // that went away): the proposal is stale, not broken. Everything else is a fault in the step's code.
    private static bool IsStaleChart(Exception ex) =>
        ex is ArgumentOutOfRangeException or IndexOutOfRangeException or KeyNotFoundException;

    // Logs a planner fault as a warning with the steps it ran (never the chart's contents) and returns the reason the
    // caller shows as an error.
    private string Fault(string what, ChartProposalKind kind, IReadOnlyList<ChartOperationStep>? steps, Exception ex)
    {
        var stepNames = steps is { Count: > 0 } ? $", steps {string.Join(", ", steps.Select(s => s.Op))}" : "";
        _logger?.Warning(AppLogCategory.Editing, $"Building {what} failed: {kind}{stepNames}.", ex);
        return $"building {what} failed ({kind}{stepNames}): {ex.GetType().Name}: {ex.Message}";
    }
}
