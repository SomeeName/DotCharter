namespace DotCharter.Services.Editing.Proposals;

/// <summary>
///     A checked proposal held for the charter. It refers to the chart by arrangement index and name,
///     level index and positions, never by object, so it was checked on a copy and is applied to the
///     live chart. Exactly one of <see cref="SoundPlan" />, <see cref="StructureChanges" /> and
///     <see cref="Tone" /> is set.
/// </summary>
public sealed record ChartProposal(
    string Id,
    string Source,
    ChartProposalKind Kind,
    int ArrangementIndex,
    string ArrangementName,
    int LevelIndex,
    FractionalPosition Start,
    FractionalPosition? End,
    int ChangeCount)
{
    /// <summary>Where it stands.</summary>
    public ChartProposalStatus Status { get; init; } = ChartProposalStatus.Held;

    /// <summary>Why it went stale, in plain English; null otherwise.</summary>
    public string? StaleReason { get; init; }

    /// <summary>The anchor, fingering or chord-name plan.</summary>
    public ChartSoundPlan? SoundPlan { get; init; }

    /// <summary>The checked structure changes, each with the anchors it brings.</summary>
    public IReadOnlyList<ChartStructureChange>? StructureChanges { get; init; }

    /// <summary>The tone change.</summary>
    public HeldToneProposal? Tone { get; init; }
}

/// <summary>What a proposal request came to: a held proposal, or the reasons it was refused.</summary>
public sealed record ChartProposalVerdict(ChartProposal? Proposal, IReadOnlyList<ChartProposalRejection> Rejections)
{
    /// <summary>True when the proposal is held for the charter.</summary>
    public bool IsHeld => Proposal is not null;

    /// <summary>A refusal with one reason.</summary>
    public static ChartProposalVerdict Refused(ChartProposalRejection rejection) => new(null, [rejection]);

    /// <summary>A refusal with one reason, built from its parts.</summary>
    public static ChartProposalVerdict Refused(string code, string reason) => Refused(new ChartProposalRejection(code, reason));
}

/// <summary>How the charter's Apply ended.</summary>
public enum ChartProposalApplyResult
{
    /// <summary>Written as one undo step.</summary>
    Applied = 0,

    /// <summary>The chart changed under it; nothing was written and it is now stale.</summary>
    Stale = 1,

    /// <summary>It is not held (already applied, rejected, withdrawn or stale).</summary>
    NotHeld = 2,

    /// <summary>No proposal has that id.</summary>
    NotFound = 3
}

/// <summary>
///     What applying a proposal would change on the live chart, read off the same composition the
///     write uses: the review's marks.
/// </summary>
public sealed record ChartProposalMarks(ChartSoundApplyTargets Sounds, ChartStructureApplyTargets Structure)
{
    /// <summary>No marks (a proposal that is not held, or whose chart is gone).</summary>
    public static readonly ChartProposalMarks None = new(ChartSoundApplyTargets.None, ChartStructureApplyTargets.None);

    /// <summary>How many marks.</summary>
    public int Count => Sounds.Count + Structure.Count;
}
