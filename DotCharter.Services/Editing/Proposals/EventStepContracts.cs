using DotCharter.Services.State;

namespace DotCharter.Services.Editing.Proposals;

/// <summary>
///     Adds Rocksmith event codes (the metronome ticks and the crowd cues of the Event dialog,
///     <see cref="DotCharter.Core.Catalogs.RsEventCatalog" />) to the marker at <see cref="At" />, which is made when the
///     arrangement has none there. Codes the marker already has stay.
/// </summary>
[ChartOperation("Add event codes (ticks, crowd cues) at a beat, as the Event dialog does; the marker is made when there is none.",
    ChartProposalRejectionCodes.UnknownArrangement, ChartProposalRejectionCodes.UnknownEvent, ChartProposalRejectionCodes.OffGrid, ChartProposalRejectionCodes.NoChange, ChartProposalRejectionCodes.StepFailed)]
public sealed record AddEventStep(ChartArrangementTarget Arrangement, FractionalPosition At, IReadOnlyList<string> Codes) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "add-event";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>
///     Sets the event codes of the marker at <see cref="At" /> to exactly <see cref="Codes" /> (none clears them), as the Event
///     dialog's tick boxes do. Codes the dialog does not offer stay on the marker; so do its section and phrase.
/// </summary>
[ChartOperation("Set the event codes of the marker at a beat to exactly the given ones, as the Event dialog does.",
    ChartProposalRejectionCodes.UnknownArrangement, ChartProposalRejectionCodes.UnknownEvent, ChartProposalRejectionCodes.OffGrid, ChartProposalRejectionCodes.UnknownMarker, ChartProposalRejectionCodes.NoChange, ChartProposalRejectionCodes.StepFailed)]
public sealed record EditEventStep(ChartArrangementTarget Arrangement, FractionalPosition At, IReadOnlyList<string> Codes) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "edit-event";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>
///     Moves the marker at <see cref="At" /> to <see cref="To" />, with its codes, section and phrase, as dragging it does
///     (<see cref="MutateEventPointsAction" />). A section may only land on a bar line.
/// </summary>
[ChartOperation("Move the marker at a beat, with its event codes, section and phrase, to another beat, as dragging it does.",
    ChartProposalRejectionCodes.UnknownArrangement, ChartProposalRejectionCodes.OffGrid, ChartProposalRejectionCodes.UnknownMarker, ChartProposalRejectionCodes.Conflict, ChartProposalRejectionCodes.NoChange, ChartProposalRejectionCodes.StepFailed)]
public sealed record MoveEventStep(ChartArrangementTarget Arrangement, FractionalPosition At, FractionalPosition To) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "move-event";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>
///     Takes event codes off the marker at <see cref="At" />: the given ones, or every one when <see cref="Codes" /> is null.
///     A marker left with no code, section or phrase is removed.
/// </summary>
[ChartOperation("Remove event codes (all when none are named) from the marker at a beat; a marker left empty is removed.",
    ChartProposalRejectionCodes.UnknownArrangement, ChartProposalRejectionCodes.UnknownEvent, ChartProposalRejectionCodes.OffGrid, ChartProposalRejectionCodes.UnknownMarker, ChartProposalRejectionCodes.NoChange, ChartProposalRejectionCodes.StepFailed)]
public sealed record RemoveEventStep(ChartArrangementTarget Arrangement, FractionalPosition At, IReadOnlyList<string>? Codes) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "remove-event";

    /// <inheritdoc />
    public override string Op => Name;
}
