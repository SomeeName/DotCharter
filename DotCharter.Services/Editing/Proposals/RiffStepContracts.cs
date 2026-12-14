using DotCharter.Services.Editing.Catalog;
using Codes = DotCharter.Services.Editing.Proposals.ChartProposalRejectionCodes;

namespace DotCharter.Services.Editing.Proposals;

/// <summary>
///     The riff library's Capture over a range: the notes and chords of <see cref="Span" />, with the hand shapes over
///     them and the anchor in force, stored as a new riff named <see cref="RiffName" />. It writes the per-user riff
///     library (<see cref="Library" />, the MCP server fills it in), not the chart.
/// </summary>
[ChartOperation("Store the notes and chords of a range, with the hand shapes over them and the FHP anchor in force, as a new riff in the riff library, as the Riff library's Capture does with a selection. It changes the riff library on disk, not the chart; undo removes the riff again.",
    Codes.UnknownArrangement, Codes.Malformed, Codes.NameInvalid, Codes.PlayOnly, Codes.NoChange, Codes.StepFailed)]
public sealed record CaptureRiffStep(ChordStepSpan Span, string RiffName, IPhraseCatalogService? Library = null) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "capture-riff";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>
///     The riff library's Paste and paste by name: a stored riff dropped at <see cref="At" />, named by its id or by a
///     name no other riff has. This one changes the chart.
/// </summary>
[ChartOperation("Paste a riff from the riff library at a position, as the Riff library's Paste and paste by name do: name it by its id (riff) or by a name only one riff has (name). Nothing already there is removed. A riff the arrangement cannot hold (a string it lacks, play-only content) is refused; one that only sounds different here (another tuning or capo) is pasted.",
    Codes.UnknownArrangement, Codes.Malformed, Codes.UnknownRiff, Codes.RiffAmbiguous, Codes.RiffDoesNotFit, Codes.NoChange, Codes.StepFailed)]
public sealed record PasteRiffStep(
    ChartArrangementTarget Arrangement,
    int? Level,
    FractionalPosition At,
    string? RiffId,
    string? RiffName,
    IPhraseCatalogService? Library = null,
    AppConfig? Config = null) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "paste-riff";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>The riff library's Rename: the riff keeps its id and file, only its name changes. The chart does not change.</summary>
[ChartOperation("Rename a riff in the riff library, as the Riff library's Rename does; the riff keeps its id. It changes the riff library file on disk, not the chart; undo puts the old name back.",
    Codes.UnknownRiff, Codes.NameInvalid, Codes.NoChange, Codes.StepFailed)]
public sealed record RenameRiffStep(string RiffId, string NewName, IPhraseCatalogService? Library = null) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "rename-riff";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>The riff library's Delete: the riff's file is removed. The chart does not change.</summary>
[ChartOperation("Delete a riff from the riff library, as the Riff library's Delete does. It changes the riff library on disk (the riff's file goes), not the chart; undo writes the file back.",
    Codes.UnknownRiff, Codes.StepFailed)]
public sealed record DeleteRiffStep(string RiffId, IPhraseCatalogService? Library = null) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "delete-riff";

    /// <inheritdoc />
    public override string Op => Name;
}
