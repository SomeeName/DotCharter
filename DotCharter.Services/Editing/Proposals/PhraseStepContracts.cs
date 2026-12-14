using Codes = DotCharter.Services.Editing.Proposals.ChartProposalRejectionCodes;

namespace DotCharter.Services.Editing.Proposals;

/// <summary>
///     Copy the notes, chords, anchors and hand shapes of the phrase iteration at <see cref="At" /> over every other
///     iteration of the same phrase, as the Phrases panel's Propagate (Tools ▸ Propagate phrase) does.
/// </summary>
[ChartOperation("Copy the notes, chords, anchors and hand shapes of the phrase iteration that starts at a position over every other iteration of that phrase (each target's span is cleared first), as the Phrases panel's Propagate does.",
    Codes.UnknownArrangement, Codes.Malformed, Codes.UnknownMarker, Codes.NoChange)]
public sealed record PropagatePhraseStep(ChartArrangementTarget Arrangement, int? Level, FractionalPosition At) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "propagate-phrase";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>
///     Put a section marker (and its phrase) at a beat, as Stamp section does with the last marker placed: a new
///     marker, or the marker there replaced with its event codes kept.
/// </summary>
[ChartOperation("Put a section marker, with an optional phrase, at a beat, as Stamp section does: a new marker, or the marker there replaced with its event codes kept.",
    Codes.UnknownArrangement, Codes.OffGrid, Codes.SectionName, Codes.PhraseName, Codes.NoChange)]
public sealed record StampSectionStep(ChartArrangementTarget Arrangement, FractionalPosition At, string Section, string? Phrase)
    : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "stamp-section";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>Rename a section in every arrangement, as the Song tab's Sections list does.</summary>
[ChartOperation("Rename every marker of a section, in every arrangement, as the Song tab's Sections list does.",
    Codes.UnknownMarker, Codes.SectionName, Codes.NoChange)]
public sealed record RenameSectionStep(string Section, string NewName) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "rename-section";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>
///     Delete a section from every arrangement, as the Song tab's Sections list does: a marker that also carries a
///     phrase keeps the phrase.
/// </summary>
[ChartOperation("Delete a section from every arrangement, as the Song tab's Sections list does; a marker that also carries a phrase keeps the phrase.",
    Codes.UnknownMarker)]
public sealed record DeleteSectionStep(string Section) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "delete-section";

    /// <inheritdoc />
    public override string Op => Name;
}
