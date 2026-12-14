namespace DotCharter.Services.Editing.Proposals;

/// <summary>
///     A checked proposal held for the charter. It refers to the chart by arrangement index and name,
///     level index and positions, never by object, so it was checked on a copy and is applied to the
///     live chart. Exactly one of <see cref="SoundPlan" />, <see cref="StructureChanges" />,
///     <see cref="Tone" />, <see cref="Operations" /> and <see cref="Revert" /> is set.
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
    /// <summary>When it was held (the host's clock); kept in the project's proposal history.</summary>
    public DateTimeOffset Created { get; init; }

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

    /// <summary>The held proposal this one builds on: it applies only after that one; null when it stands alone.</summary>
    public string? BaseId { get; init; }

    /// <summary>The chart steps and the project revision they were checked against.</summary>
    public HeldChartOperations? Operations { get; init; }

    /// <summary>
    ///     The chart findings an anchor, fingering, chord-name or structure proposal would clear, from the same before/after
    ///     check that finds added ones; null for the kinds that have no such check (the tone kinds), and for chart steps,
    ///     which keep theirs in <see cref="HeldChartOperations.Cleared" />.
    /// </summary>
    public IReadOnlyList<ClearedFinding>? ClearedFindings { get; init; }

    /// <summary>A revert: the applied proposal it takes back and what that one changed.</summary>
    public HeldRevert? Revert { get; init; }

    /// <summary>
    ///     Once applied, what it changed, so it can be reverted; only chart steps with a footprint keep one, and only the
    ///     newest <see cref="ChartProposalHost.MaxRevertable" /> applied proposals.
    /// </summary>
    public ChartAppliedChange? Applied { get; init; }

    /// <summary>The id of the revert that took this applied proposal back; null while none did.</summary>
    public string? RevertedBy { get; init; }

    /// <summary>
    ///     The charter's one-line reason for rejecting it or, on an applied proposal, for reverting it; null when none was
    ///     given. A revert carries the reason its charter gave until it is applied, then the reverted proposal does.
    /// </summary>
    public string? Reason { get; init; }

    /// <summary>The project revision right after it was applied (a <c>get_changes</c> starting point); null until then.</summary>
    public long? AppliedRevision { get; init; }

    /// <summary>When the charter accepted only some of the steps: which went in and which were left out, with the notes; null for a whole accept.</summary>
    public ChartPartialAccept? Partial { get; init; }
}

/// <summary>
///     What a proposal request came to: a held proposal, or the reasons it was refused. Every problem the checks found
///     is listed, each at its own spot, up to <see cref="MaxRejections" />. A dry run (<see cref="IsDryRun" />) carries the
///     proposal it would have held, with no id, and holds nothing.
/// </summary>
public sealed record ChartProposalVerdict(ChartProposal? Proposal, IReadOnlyList<ChartProposalRejection> Rejections)
{
    /// <summary>The most rejections one answer lists; past that one more row says how many were left out.</summary>
    public const int MaxRejections = 100;

    /// <summary>
    ///     The steps left out because they could not run, one rejection each, when the request asked for that
    ///     (<see cref="ChartProposalRequest.SkipFailingSteps" />); the proposal holds the others. Empty otherwise.
    /// </summary>
    public IReadOnlyList<ChartProposalRejection> Skipped { get; init; } = [];

    /// <summary>What the steps changed that their counts do not say, one line each (for example the markers a fitted structure copy moved or renamed).</summary>
    public IReadOnlyList<string> Notes { get; init; } = [];

    /// <summary>True when the request was only checked (<see cref="ChartProposalRequest.DryRun" />): nothing was held.</summary>
    public bool IsDryRun { get; init; }

    /// <summary>
    ///     In a dry run, what the proposal would change (hand shapes, anchors, templates); for refused chart steps, what
    ///     the steps that could run would change. Null outside a dry run.
    /// </summary>
    public ChartChangePreview? Preview { get; init; }

    /// <summary>
    ///     In a dry run, why the preview could not be built when a step's planner failed (a bug, not a stale chart);
    ///     <see cref="Preview" /> is then empty and the caller must show this as an error, not as "no change". Null
    ///     otherwise.
    /// </summary>
    public string? PreviewError { get; init; }

    /// <summary>True when the proposal is held for the charter.</summary>
    public bool IsHeld => Proposal is not null && !IsDryRun;

    /// <summary>True when the checks found nothing wrong (held, or would have been in a dry run).</summary>
    public bool Passed => Proposal is not null;

    /// <summary>A refusal with one reason.</summary>
    public static ChartProposalVerdict Refused(ChartProposalRejection rejection) => new(null, [rejection]);

    /// <summary>A refusal with one reason, built from its parts.</summary>
    public static ChartProposalVerdict Refused(string code, string reason) => Refused(new ChartProposalRejection(code, reason));

    /// <summary>A refusal with every reason the checks found, cut to <see cref="MaxRejections" /> rows.</summary>
    public static ChartProposalVerdict Refused(IReadOnlyList<ChartProposalRejection> rejections)
    {
        ArgumentNullException.ThrowIfNull(rejections);
        if (rejections.Count <= MaxRejections) return new(null, rejections);
        var left = rejections.Count - MaxRejections;
        return new(null, [.. rejections.Take(MaxRejections), new ChartProposalRejection(ChartProposalRejectionCodes.MoreRejections,
            $"{left} more problem(s) are not listed; fix these and send it again")]);
    }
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
    NotFound = 3,

    /// <summary>
    ///     Adding its silence failed (the status line says why), so nothing was written and no later step ran; it
    ///     stays held, so it can be applied again once the cause is fixed.
    /// </summary>
    SilenceFailed = 4,

    /// <summary>
    ///     A proposal that runs one of the app's audio commands (attach audio, audio from YouTube, separate stems) did not
    ///     finish it, or the app has no such command; the command reports why, and the proposal keeps waiting.
    /// </summary>
    MediaFailed = 5,

    /// <summary>
    ///     It builds on a proposal that is not applied yet (<see cref="ChartProposalHost.WaitingForBase" /> says which); nothing
    ///     was written and it keeps waiting.
    /// </summary>
    BaseNotApplied = 6,

    /// <summary>
    ///     Only some of the steps were asked for (<see cref="ChartProposalHost.ApplySelected" />) and that cannot be done: the
    ///     proposal is not a chart-steps one, a ticked step needs an unticked one, or nothing is ticked. Nothing was written; it
    ///     keeps waiting.
    /// </summary>
    PartialRefused = 7
}

/// <summary>
///     What "Apply all" did: the proposals it applied, in order, and the first one it could not apply with why
///     (<see cref="StoppedAt" /> is null and <see cref="StopResult" /> is Applied when every held proposal went in).
/// </summary>
public sealed record ChartProposalApplyAllResult(IReadOnlyList<string> Applied, string? StoppedAt, ChartProposalApplyResult StopResult);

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
