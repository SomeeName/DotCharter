using Codes = DotCharter.Services.Editing.Proposals.ChartProposalRejectionCodes;

namespace DotCharter.Services.Editing.Proposals;

/// <summary>
///     Put an FHP anchor at <see cref="At" /> on one level (the hardest when <see cref="Level" /> is null), as the
///     editor's anchor tool does: a new anchor, or the fret (and width) of the one already there. A new anchor without a
///     width takes the width of the anchor in force before it, else 4, as the tool does. No note is quoted.
/// </summary>
[ChartOperation("Put an FHP anchor with a fret (and optional width) at one position of one level: a new anchor, or the one there changed. No note is quoted.",
    Codes.UnknownArrangement, Codes.Malformed, Codes.OffGrid, Codes.AnchorBelowCapo, Codes.AnchorRange, Codes.NoChange)]
public sealed record SetAnchorStep(ChartArrangementTarget Arrangement, int? Level, FractionalPosition At, int Fret, int? Width)
    : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "set-anchor";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>Move the FHP anchor at <see cref="At" /> to <see cref="MoveTo" />, keeping its fret and width.</summary>
[ChartOperation("Move the FHP anchor at one position of one level to another position, keeping its fret and width.",
    Codes.UnknownArrangement, Codes.Malformed, Codes.OffGrid, Codes.AnchorPlacement, Codes.NoChange)]
public sealed record MoveAnchorStep(ChartArrangementTarget Arrangement, int? Level, FractionalPosition At, FractionalPosition MoveTo)
    : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "move-anchor";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>Delete the FHP anchor at <see cref="At" />, as the editor's Delete does on a selected anchor.</summary>
[ChartOperation("Delete the FHP anchor at one position of one level.",
    Codes.UnknownArrangement, Codes.Malformed, Codes.OffGrid, Codes.AnchorPlacement)]
public sealed record RemoveAnchorStep(ChartArrangementTarget Arrangement, int? Level, FractionalPosition At) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "remove-anchor";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>Set the width of the FHP anchor at <see cref="At" />, keeping its fret.</summary>
[ChartOperation("Set the width of the FHP anchor at one position of one level, keeping its fret.",
    Codes.UnknownArrangement, Codes.Malformed, Codes.OffGrid, Codes.AnchorPlacement, Codes.AnchorRange, Codes.NoChange)]
public sealed record SetAnchorWidthStep(ChartArrangementTarget Arrangement, int? Level, FractionalPosition At, int Width)
    : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "set-anchor-width";

    /// <inheritdoc />
    public override string Op => Name;
}
