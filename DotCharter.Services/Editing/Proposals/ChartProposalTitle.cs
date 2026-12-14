namespace DotCharter.Services.Editing.Proposals;

/// <summary>
///     A short title for a proposal in the project's history (<see cref="ProposalHistoryEntry" />): the step names of a
///     chart-steps proposal ("steps: set-tempo, add-section"), the proposal a revert takes back, or the kind and where it
///     works.
/// </summary>
public static class ChartProposalTitle
{
    /// <summary>How many step names a title lists before it counts the rest.</summary>
    public const int MaxStepNames = 5;

    /// <summary>The title of <paramref name="proposal" />.</summary>
    public static string Of(ChartProposal proposal)
    {
        ArgumentNullException.ThrowIfNull(proposal);
        if (proposal.Revert is { } revert) return "revert of " + revert.Of;
        if (proposal.Operations is { } operations)
        {
            var names = operations.Steps.Select(s => s.Op).Distinct(StringComparer.Ordinal).ToList();
            var shown = string.Join(", ", names.Take(MaxStepNames));
            return names.Count > MaxStepNames ? $"steps: {shown} and {names.Count - MaxStepNames} more" : "steps: " + shown;
        }

        var kind = proposal.Kind.ToString().ToLowerInvariant();
        if (proposal.Tone is { } tone) return kind + " " + tone.Subject;
        return string.IsNullOrEmpty(proposal.ArrangementName) ? kind : kind + " in " + proposal.ArrangementName;
    }
}
