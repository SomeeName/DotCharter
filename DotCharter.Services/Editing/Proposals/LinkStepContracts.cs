using DotCharter.Core.Linking;

namespace DotCharter.Services.Editing.Proposals;

/// <summary>
///     A run of whole measures a link step names: <c>[Start, End)</c> on the beat grid in one named arrangement. The
///     server turns the client's measure numbers into beats; the link rules check that the run is whole measures.
/// </summary>
public sealed record LinkRunTarget(ChartArrangementTarget Arrangement, FractionalPosition Start, FractionalPosition End);

/// <summary>A link group a step names: its id AND its letter, so a group that was replaced or relettered never matches.</summary>
public sealed record LinkGroupTarget(string Id, string Letter)
{
    /// <summary>The group of <paramref name="project" /> this names, or null when id and letter do not meet.</summary>
    public LinkGroup? Resolve(ChartProject project) =>
        project.LinkGroups.FirstOrDefault(g => string.Equals(g.Id, Id, StringComparison.Ordinal) &&
            string.Equals(g.Letter, Letter, StringComparison.Ordinal));
}

/// <summary>
///     Links runs that already play the same as one new group (<see cref="Linking.LinkGroupCreator.TryBuild" />, the
///     editor's Link command): compatible arrangements, whole measures of the same shape, no overlap, equal under
///     <see cref="Rule" />. No <see cref="GroupName" /> takes the section the first run starts in.
/// </summary>
[ChartOperation("Link runs of measures that already play the same as one new link group, as the editor's Link does.",
    ChartProposalRejectionCodes.UnknownArrangement, ChartProposalRejectionCodes.StepFailed)]
public sealed record CreateLinkStep(IReadOnlyList<LinkRunTarget> Runs, string? GroupName, MeasureContentOptions Rule) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "create-link";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>
///     Finds what repeats in <see cref="Arrangements" /> and links every clean match as Link all does
///     (<see cref="Linking.LinkSuggestionFinder.LinkAll" />); near matches are skipped.
/// </summary>
[ChartOperation("Link every clean link suggestion in the named arrangements, as Link all does.",
    ChartProposalRejectionCodes.UnknownArrangement, ChartProposalRejectionCodes.StepFailed)]
public sealed record LinkAllStep(IReadOnlyList<ChartArrangementTarget> Arrangements, MeasureContentOptions Rule) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "link-all";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>Adds runs that play the same as <see cref="Group" />'s copies to it (<see cref="Linking.LinkGroupEdits.AddPlacement(ChartProject, string, Linking.LinkRunRequest)" />).</summary>
[ChartOperation("Add runs of measures to an existing link group.",
    ChartProposalRejectionCodes.UnknownArrangement, ChartProposalRejectionCodes.UnknownLinkGroup, ChartProposalRejectionCodes.StepFailed)]
public sealed record AddLinkPlacementStep(LinkGroupTarget Group, IReadOnlyList<LinkRunTarget> Runs) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "add-link-placement";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>Takes placements out of <see cref="Group" /> (<see cref="Linking.LinkGroupEdits.Unlink" />); a group left with one dissolves.</summary>
[ChartOperation("Take runs of measures out of a link group.",
    ChartProposalRejectionCodes.UnknownArrangement, ChartProposalRejectionCodes.UnknownLinkGroup, ChartProposalRejectionCodes.StepFailed)]
public sealed record UnlinkStep(LinkGroupTarget Group, IReadOnlyList<LinkRunTarget> Runs) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "unlink";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>
///     Takes every link out of <see cref="Arrangements" />, or out of the whole project when none are named
///     (<see cref="Linking.LinkGroupEdits.Unlink" /> and <see cref="Linking.LinkGroupEdits.Delete" />, one group at a
///     time). A group left with one placement dissolves; placements in other arrangements stay linked.
/// </summary>
[ChartOperation("Remove every link group and placement from the named arrangements, or from the whole project when none are named.",
    ChartProposalRejectionCodes.UnknownArrangement, ChartProposalRejectionCodes.StepFailed)]
public sealed record UnlinkAllStep(IReadOnlyList<ChartArrangementTarget>? Arrangements) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "unlink-all";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>One group per arrangement (<see cref="Linking.LinkGroupEdits.SplitByArrangement" />).</summary>
[ChartOperation("Split a link group into one group per arrangement.",
    ChartProposalRejectionCodes.UnknownLinkGroup, ChartProposalRejectionCodes.StepFailed)]
public sealed record SplitLinkGroupStep(LinkGroupTarget Group) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "split-link-group";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>Renames <see cref="Group" /> (<see cref="Linking.LinkGroupEdits.Rename" />).</summary>
[ChartOperation("Rename a link group.",
    ChartProposalRejectionCodes.UnknownLinkGroup, ChartProposalRejectionCodes.StepFailed)]
public sealed record RenameLinkGroupStep(LinkGroupTarget Group, string NewName) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "rename-link-group";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>
///     Copies the bar at <see cref="Bar" /> onto every bar of <see cref="Arrangement" /> that nearly repeats it
///     (<see cref="Linking.NearRepeatCopy.Plan" />, the editor's "Copy bar to near repeats"): the whole bar, or
///     with <see cref="EditedNotesOnly" /> only the notes where they differ. With <see cref="Link" /> the bars are then
///     linked to it. Bars that already play it exactly are left alone.
/// </summary>
[ChartOperation("Copy one bar onto every bar of its arrangement that nearly repeats it (all but one or two notes the same), optionally linking them.",
    ChartProposalRejectionCodes.UnknownArrangement, ChartProposalRejectionCodes.StepFailed)]
public sealed record CopyToNearRepeatsStep(ChartArrangementTarget Arrangement, FractionalPosition Bar, bool EditedNotesOnly, bool Link,
    MeasureContentOptions Rule) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "copy-to-near-repeats";

    /// <inheritdoc />
    public override string Op => Name;
}
