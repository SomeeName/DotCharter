using Codes = DotCharter.Services.Editing.Proposals.ChartProposalRejectionCodes;

namespace DotCharter.Services.Editing.Proposals;

/// <summary>
///     Set the notes of the chord at <see cref="At" /> to <see cref="Frets" /> (one entry per string, -1 for a string that
///     is not played), as the Chord shapes palette does when a shape is clicked at a position: a chord there is reshaped,
///     single notes there are promoted into a chord, nothing there makes a new chord. The shape is found or made through
///     the editor's template resolver, so the chord and its template always agree.
/// </summary>
[ChartOperation("Set the frets of the chord at a position (one entry per string, -1 = not played): reshapes the chord there, promotes the single notes there into a chord, or makes a chord, as the editor's Chord shapes palette does.",
    Codes.Malformed, Codes.UnknownArrangement, Codes.StepFailed, Codes.NoChange)]
public sealed record SetChordFretsStep(ChartArrangementTarget Arrangement, int? Level, FractionalPosition At, IReadOnlyList<int> Frets) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "set-chord-frets";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>Repeat previous chord: the shape of the nearest chord before <see cref="At" />, placed at <see cref="At" />.</summary>
[ChartOperation("Place a copy of the nearest chord before a position at that position, as the editor's Repeat previous chord command does.",
    Codes.Malformed, Codes.UnknownArrangement, Codes.StepFailed, Codes.NoChange)]
public sealed record RepeatPreviousChordStep(ChartArrangementTarget Arrangement, int? Level, FractionalPosition At) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "repeat-previous-chord";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>
///     Add a chord template to an arrangement: <see cref="Frets" /> and <see cref="Fingers" /> are one entry per string (-1
///     for none). A null <see cref="Fingers" /> takes the editor's suggested fingering, and a blank
///     <see cref="Name" /> the suggested name.
/// </summary>
[ChartOperation("Add a chord template (name, frets and fingers per string, -1 = none, arpeggio flag) to an arrangement, so a chord or hand shape can point at it; a missing fingering or blank name takes the editor's suggestion.",
    Codes.Malformed, Codes.UnknownArrangement, Codes.StepFailed, Codes.NoChange)]
public sealed record AddChordTemplateStep(
    ChartArrangementTarget Arrangement, string? Name, IReadOnlyList<int> Frets, IReadOnlyList<int>? Fingers, bool AsArpeggio) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string StepName = "add-chord-template";

    /// <inheritdoc />
    public override string Op => StepName;
}

/// <summary>
///     Edit the chord template <see cref="TemplateId" /> for every use it has, as the Edit shape dialog's Every use does:
///     whatever is not null replaces the template's name, frets, fingers or arpeggio flag, and the chords on it follow.
/// </summary>
[ChartOperation("Edit a chord template for every chord and hand shape that uses it: a new name, frets, fingers (one entry per string, -1 = none) or arpeggio flag, as the editor's Edit shape dialog does for every use.",
    Codes.Malformed, Codes.UnknownArrangement, Codes.StepFailed, Codes.NoChange)]
public sealed record EditChordTemplateStep(
    ChartArrangementTarget Arrangement, int TemplateId, string? Name, IReadOnlyList<int>? Frets, IReadOnlyList<int>? Fingers, bool? AsArpeggio) : ChartOperationStep, IChordTemplateStep
{
    /// <inheritdoc />
    public IReadOnlyDictionary<string, string>? TemplateFrets { get; init; }

    /// <inheritdoc />
    public ChartArrangementTarget TemplateArrangement => Arrangement;

    /// <inheritdoc />
    public IReadOnlyDictionary<string, int> TemplateIds =>
        ChordTemplateRefs.Ids((ChordTemplateRefs.TemplateId, TemplateId));

    /// <inheritdoc />
    public ChartOperationStep WithTemplateFrets(IReadOnlyDictionary<string, string> frets) => this with { TemplateFrets = frets };

    /// <inheritdoc />
    public ChartOperationStep WithTemplateIds(IReadOnlyDictionary<string, int> ids) =>
        this with { TemplateId = ids[ChordTemplateRefs.TemplateId] };

    /// <summary>The name of this step.</summary>
    public const string StepName = "edit-chord-template";

    /// <inheritdoc />
    public override string Op => StepName;
}
