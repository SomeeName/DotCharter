using Codes = DotCharter.Services.Editing.Proposals.ChartProposalRejectionCodes;

namespace DotCharter.Services.Editing.Proposals;

/// <summary>
///     One phrase or section marker added or removed, checked by the same rules as a structure proposal
///     (<see cref="ChartStructureProposalValidator" />): a section starts on a bar line, a phrase on a beat, the name is
///     one Rocksmith keeps, and a remove quotes the marker's name as read. An added phrase brings the FHP anchor it needs
///     on every level (E06), as a structure proposal's does.
/// </summary>
public abstract record StructureMarkerStep(ChartArrangementTarget Arrangement, FractionalPosition At, string Name) : ChartOperationStep
{
    /// <summary>The structure change this step makes.</summary>
    public abstract ChartStructureChange Change { get; }
}

/// <summary>Add a phrase marker named <see cref="StructureMarkerStep.Name" /> on a beat.</summary>
[ChartOperation("Add a phrase on a beat, as a structure proposal does; it brings the FHP anchor it needs on every level, and with splitHandShapesAtMarkers a hand shape held across it is split there.",
    Codes.UnknownArrangement, Codes.OffGrid, Codes.PhraseName, Codes.Conflict)]
public sealed record AddPhraseStep(ChartArrangementTarget Arrangement, FractionalPosition At, string Name)
    : StructureMarkerStep(Arrangement, At, Name)
{
    /// <summary>
    ///     Not null: a hand shape held across the new phrase start is split there on every level, with these settings
    ///     (the MCP server fills them in), as the editor's Split hand shape does.
    /// </summary>
    public AppConfig? SplitHandShapes { get; init; }

    /// <summary>The name of this step.</summary>
    public const string StepName = "add-phrase";

    /// <inheritdoc />
    public override string Op => StepName;

    /// <inheritdoc />
    public override ChartStructureChange Change =>
        new(ChartStructureOp.Add, ChartStructureKind.Phrase, null, null, At, Name) { SplitHandShapes = SplitHandShapes };
}

/// <summary>Remove the phrase marker at a position, quoting its name, or by the position alone when the name is empty.</summary>
[ChartOperation("Remove the phrase at a position, quoting its name as read or giving the position alone, as a structure proposal does.",
    Codes.UnknownArrangement, Codes.UnknownMarker)]
public sealed record RemovePhraseStep(ChartArrangementTarget Arrangement, FractionalPosition At, string Name)
    : StructureMarkerStep(Arrangement, At, Name)
{
    /// <summary>The name of this step.</summary>
    public const string StepName = "remove-phrase";

    /// <inheritdoc />
    public override string Op => StepName;

    /// <inheritdoc />
    public override ChartStructureChange Change => new(ChartStructureOp.Remove, ChartStructureKind.Phrase, At, Name, null, null);
}

/// <summary>Add a section marker named <see cref="StructureMarkerStep.Name" /> on a bar line.</summary>
[ChartOperation("Add a section on a bar line, as a structure proposal does.",
    Codes.UnknownArrangement, Codes.OffGrid, Codes.SectionName, Codes.Conflict)]
public sealed record AddSectionStep(ChartArrangementTarget Arrangement, FractionalPosition At, string Name)
    : StructureMarkerStep(Arrangement, At, Name)
{
    /// <summary>The name of this step.</summary>
    public const string StepName = "add-section";

    /// <inheritdoc />
    public override string Op => StepName;

    /// <inheritdoc />
    public override ChartStructureChange Change => new(ChartStructureOp.Add, ChartStructureKind.Section, null, null, At, Name);
}

/// <summary>Remove the section marker at a position, quoting its name, or by the position alone when the name is empty.</summary>
[ChartOperation("Remove the section at a position, quoting its name as read or giving the position alone, as a structure proposal does.",
    Codes.UnknownArrangement, Codes.UnknownMarker)]
public sealed record RemoveSectionStep(ChartArrangementTarget Arrangement, FractionalPosition At, string Name)
    : StructureMarkerStep(Arrangement, At, Name)
{
    /// <summary>The name of this step.</summary>
    public const string StepName = "remove-section";

    /// <inheritdoc />
    public override string Op => StepName;

    /// <inheritdoc />
    public override ChartStructureChange Change => new(ChartStructureOp.Remove, ChartStructureKind.Section, At, Name, null, null);
}

/// <summary>One spot of a <see cref="SetStructureStep" />: a phrase named <see cref="Name" /> and, unless <see cref="PhraseOnly" />, a section of the same name.</summary>
public sealed record StructureRow(FractionalPosition At, string Name, bool PhraseOnly = false);

/// <summary>
///     Lay out a whole structure in one step: every row is an <see cref="AddPhraseStep" /> and, unless it is phrase only,
///     an <see cref="AddSectionStep" /> at the same spot, run in row order, so anchors and hand shape splits behave as the
///     pair of add steps does. With <see cref="Replace" /> the arrangement's own sections and phrases go first.
/// </summary>
[ChartOperation("Lay out a whole structure from rows of at, name and optional phraseOnly: each row adds a phrase and its section, as addPhrase and addSection do; replace clears the arrangement's markers first.",
    Codes.UnknownArrangement, Codes.Malformed, Codes.OffGrid, Codes.PhraseName, Codes.SectionName, Codes.Conflict, Codes.UnknownMarker)]
public sealed record SetStructureStep(ChartArrangementTarget Arrangement, IReadOnlyList<StructureRow> Rows, bool Replace) : ChartOperationStep
{
    /// <summary>Not null: a hand shape held across a new phrase start is split there, as <see cref="AddPhraseStep.SplitHandShapes" /> does.</summary>
    public AppConfig? SplitHandShapes { get; init; }

    /// <summary>The name of this step.</summary>
    public const string Name = "set-structure";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>
///     Set which project tones an arrangement uses and which one it starts on, the edit of an arrangement tones proposal
///     (<see cref="ToneProposalPlanner.Slots" />) as a step. A part left out (null) stays.
/// </summary>
[ChartOperation("Set which project tones an arrangement uses (the full list of tone keys) and which one it starts on, as an arrangement tones proposal does; a part left out stays.",
    Codes.UnknownArrangement, Codes.Malformed, Codes.UnknownTone, Codes.Duplicate, Codes.ToneInUse, Codes.NoChange)]
public sealed record SetArrangementTonesStep(ChartArrangementTarget Arrangement, string? Default, IReadOnlyList<string>? Tones)
    : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "set-arrangement-tones";

    /// <inheritdoc />
    public override string Op => Name;
}
