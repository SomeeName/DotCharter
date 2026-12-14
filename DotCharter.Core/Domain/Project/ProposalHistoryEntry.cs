namespace DotCharter.Core.Domain.Project;

/// <summary>How a proposal left the review list.</summary>
public enum ProposalOutcome
{
    /// <summary>The charter applied it.</summary>
    Applied = 0,

    /// <summary>The charter rejected it.</summary>
    Rejected = 1,

    /// <summary>The app that sent it took it back.</summary>
    Discarded = 2,

    /// <summary>A newer proposal from the same app took its place.</summary>
    Superseded = 3
}

/// <summary>Who decided a proposal's outcome.</summary>
public enum ProposalActor
{
    /// <summary>The person charting, in the app.</summary>
    Charter = 0,

    /// <summary>An AI app over MCP.</summary>
    Mcp = 1
}

/// <summary>
///     One finished proposal, kept in the project file (<c>dcProposalHistory</c>) so an AI app can still tell after a
///     restart whether a proposal was applied or lost: its id, a short title, when it was made, how it ended, when and by
///     whom. <see cref="ChartProject.ProposalHistory" /> keeps the newest <see cref="MaxEntries" />. Not chart content:
///     nothing undoes it.
/// </summary>
public sealed record ProposalHistoryEntry(
    string Id,
    string Title,
    DateTimeOffset Created,
    ProposalOutcome Status,
    DateTimeOffset At,
    ProposalActor By)
{
    /// <summary>How many entries a project keeps; the oldest go first.</summary>
    public const int MaxEntries = 200;

    /// <summary>Adds <paramref name="entry" /> to <paramref name="project" />'s history and drops the oldest past <see cref="MaxEntries" />.</summary>
    public static void Record(ChartProject project, ProposalHistoryEntry entry)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(entry);
        project.ProposalHistory.Add(entry);
        while (project.ProposalHistory.Count > MaxEntries) project.ProposalHistory.RemoveAt(0);
    }
}
