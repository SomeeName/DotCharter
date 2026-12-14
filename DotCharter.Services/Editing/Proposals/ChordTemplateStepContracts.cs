using Codes = DotCharter.Services.Editing.Proposals.ChartProposalRejectionCodes;

namespace DotCharter.Services.Editing.Proposals;

/// <summary>
///     Point the chords of <see cref="Span" /> (and the hand shapes over them) at the existing template
///     <see cref="TemplateId" />, as picking a shape for selected chords in the chord template editor does. With
///     <see cref="OnlyFromTemplateId" /> only the chords and hand shapes on that template move. A span whose end equals
///     its start names the one position <see cref="ChordStepSpan.Start" />.
/// </summary>
[ChartOperation("Point the chords in a range (or at one position), and the hand shapes over them, at an existing chord template, as picking a shape for selected chords in the editor does; onlyFromTemplateId moves only the chords on that template. Refused when the template's frets are not a chord's.",
    Codes.Malformed, Codes.UnknownArrangement, Codes.StepFailed, Codes.UnknownTemplate, Codes.TemplateFrets, Codes.NoChange)]
public sealed record ApplyChordTemplateStep(ChordStepSpan Span, int TemplateId, int? OnlyFromTemplateId) : ChartOperationStep, IChordTemplateStep
{
    /// <inheritdoc />
    public IReadOnlyDictionary<string, string>? TemplateFrets { get; init; }

    /// <inheritdoc />
    public ChartArrangementTarget TemplateArrangement => Span.Arrangement;

    /// <inheritdoc />
    public IReadOnlyDictionary<string, int> TemplateIds =>
        ChordTemplateRefs.Ids((ChordTemplateRefs.TemplateId, TemplateId), (ChordTemplateRefs.OnlyFromTemplateId, OnlyFromTemplateId));

    /// <inheritdoc />
    public ChartOperationStep WithTemplateFrets(IReadOnlyDictionary<string, string> frets) => this with { TemplateFrets = frets };

    /// <inheritdoc />
    public ChartOperationStep WithTemplateIds(IReadOnlyDictionary<string, int> ids) =>
        this with { TemplateId = ids[ChordTemplateRefs.TemplateId], OnlyFromTemplateId = ChordTemplateRefs.Optional(ids, ChordTemplateRefs.OnlyFromTemplateId) };

    /// <summary>The name of this step.</summary>
    public const string Name = "apply-chord-template";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>
///     Merge the chord template <see cref="FromTemplateId" /> into <see cref="IntoTemplateId" />, as the Chord shapes
///     panel's Merge into does: every use moves over and the emptied template goes.
/// </summary>
[ChartOperation("Move every chord and hand shape on one chord template onto another with the same frets and arpeggio flavour, and remove the emptied template, as the Chord shapes panel's Merge into does.",
    Codes.UnknownArrangement, Codes.StepFailed, Codes.UnknownTemplate, Codes.SameTemplate, Codes.TemplateFrets, Codes.TemplateArpeggio, Codes.TemplateUnused)]
public sealed record MergeChordTemplateStep(ChartArrangementTarget Arrangement, int FromTemplateId, int IntoTemplateId) : ChartOperationStep, IChordTemplateStep
{
    /// <inheritdoc />
    public IReadOnlyDictionary<string, string>? TemplateFrets { get; init; }

    /// <inheritdoc />
    public ChartArrangementTarget TemplateArrangement => Arrangement;

    /// <inheritdoc />
    public IReadOnlyDictionary<string, int> TemplateIds =>
        ChordTemplateRefs.Ids((ChordTemplateRefs.FromTemplateId, FromTemplateId), (ChordTemplateRefs.IntoTemplateId, IntoTemplateId));

    /// <inheritdoc />
    public ChartOperationStep WithTemplateFrets(IReadOnlyDictionary<string, string> frets) => this with { TemplateFrets = frets };

    /// <inheritdoc />
    public ChartOperationStep WithTemplateIds(IReadOnlyDictionary<string, int> ids) =>
        this with { FromTemplateId = ids[ChordTemplateRefs.FromTemplateId], IntoTemplateId = ids[ChordTemplateRefs.IntoTemplateId] };

    /// <summary>The name of this step.</summary>
    public const string Name = "merge-chord-template";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>Remove every chord template nothing in the arrangement uses, as the Chord shapes panel's Remove unused does.</summary>
[ChartOperation("Remove every chord template no chord or hand shape of the arrangement uses, as the Chord shapes panel's Remove unused does.",
    Codes.UnknownArrangement, Codes.StepFailed, Codes.NoChange)]
public sealed record RemoveUnusedChordTemplatesStep(ChartArrangementTarget Arrangement) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "remove-unused-chord-templates";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>Delete the chord template <see cref="TemplateId" />, as the Chord shapes panel's Delete does: refused while anything uses it.</summary>
[ChartOperation("Delete one chord template, as the Chord shapes panel's Delete does; refused with template-in-use while a chord or hand shape on any level uses it (merge it into another first).",
    Codes.UnknownArrangement, Codes.StepFailed, Codes.UnknownTemplate, Codes.TemplateInUse)]
public sealed record DeleteChordTemplateStep(ChartArrangementTarget Arrangement, int TemplateId) : ChartOperationStep, IChordTemplateStep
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
    public const string Name = "delete-chord-template";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>
///     Give some uses of the chord template <see cref="TemplateId" /> a copy of their own, as the Chord shapes panel's
///     Split off selection does. The MCP has no selection, so the uses are the chords and hand shapes on the template
///     that start in <see cref="Span" /> (one position when its end equals its start) or, when given, exactly at
///     <see cref="Positions" />.
/// </summary>
[ChartOperation("Give the chords and hand shapes on one chord template that start in a range, at one position or at listed positions a copy of the template of their own (same frets, fingers, name and arpeggio flavour), as the Chord shapes panel's Split off selection does. Refused with every-use when that is every use of the template.",
    Codes.Malformed, Codes.UnknownArrangement, Codes.StepFailed, Codes.UnknownTemplate, Codes.NoChange, Codes.EveryUse)]
public sealed record SplitChordTemplateStep(ChordStepSpan Span, int TemplateId, IReadOnlyList<FractionalPosition>? Positions) : ChartOperationStep, IChordTemplateStep
{
    /// <inheritdoc />
    public IReadOnlyDictionary<string, string>? TemplateFrets { get; init; }

    /// <inheritdoc />
    public ChartArrangementTarget TemplateArrangement => Span.Arrangement;

    /// <inheritdoc />
    public IReadOnlyDictionary<string, int> TemplateIds =>
        ChordTemplateRefs.Ids((ChordTemplateRefs.TemplateId, TemplateId));

    /// <inheritdoc />
    public ChartOperationStep WithTemplateFrets(IReadOnlyDictionary<string, string> frets) => this with { TemplateFrets = frets };

    /// <inheritdoc />
    public ChartOperationStep WithTemplateIds(IReadOnlyDictionary<string, int> ids) =>
        this with { TemplateId = ids[ChordTemplateRefs.TemplateId] };

    /// <summary>The name of this step.</summary>
    public const string Name = "split-chord-template";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>Pin or unpin the chord template <see cref="TemplateId" />, as a Chord shapes card's Pin grip does.</summary>
[ChartOperation("Pin or unpin one chord template, as a Chord shapes card's Pin grip does: automatic fingering leaves a pinned grip as it is. A ghost grip is pinned by definition and refused with ghost-grip.",
    Codes.UnknownArrangement, Codes.StepFailed, Codes.UnknownTemplate, Codes.GhostGrip, Codes.NoChange)]
public sealed record SetChordTemplatePinnedStep(ChartArrangementTarget Arrangement, int TemplateId, bool Pinned) : ChartOperationStep, IChordTemplateStep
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
    public const string Name = "set-chord-template-pinned";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>
///     Name the chord template <see cref="TemplateId" /> with a name the chord panel suggests for its frets
///     (<see cref="ChordName" />, or the first suggestion when left out), for every use, as picking a suggested name does.
/// </summary>
[ChartOperation("Give one chord template a name the chord panel suggests for its frets (name, or the first suggestion when left out), for every use of it, as picking a suggested name does. Refused with no-suggestion when there is none and not-offered for a name the panel does not suggest.",
    Codes.UnknownArrangement, Codes.StepFailed, Codes.UnknownTemplate, Codes.NoSuggestion, Codes.NotOffered, Codes.NoChange)]
public sealed record ApplySuggestedChordNameStep(ChartArrangementTarget Arrangement, int TemplateId, string? ChordName, ChordNamingStyle NamingStyle)
    : ChartOperationStep, IChordTemplateStep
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
    public const string Name = "apply-suggested-chord-name";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>
///     Point the chords and hand shapes on template <see cref="TemplateId" /> that start in <see cref="Span" /> at
///     <see cref="IntoTemplateId" />, an existing shape that contains it, as the chord panel's containing-shape offer
///     does: a bar built over one note then wears the whole grip.
/// </summary>
[ChartOperation("Point the chords and hand shapes on one chord template that start in a range (or at one position) at an existing shape that contains it (intoTemplateId, one the chord panel offers: the same frets plus more strings), as picking a containing shape does. Refused with not-offered when intoTemplateId does not contain the template.",
    Codes.Malformed, Codes.UnknownArrangement, Codes.StepFailed, Codes.UnknownTemplate, Codes.NotOffered, Codes.NoChange)]
public sealed record ApplyContainingShapeStep(ChordStepSpan Span, int TemplateId, int IntoTemplateId) : ChartOperationStep, IChordTemplateStep
{
    /// <inheritdoc />
    public IReadOnlyDictionary<string, string>? TemplateFrets { get; init; }

    /// <inheritdoc />
    public ChartArrangementTarget TemplateArrangement => Span.Arrangement;

    /// <inheritdoc />
    public IReadOnlyDictionary<string, int> TemplateIds =>
        ChordTemplateRefs.Ids((ChordTemplateRefs.TemplateId, TemplateId), (ChordTemplateRefs.IntoTemplateId, IntoTemplateId));

    /// <inheritdoc />
    public ChartOperationStep WithTemplateFrets(IReadOnlyDictionary<string, string> frets) => this with { TemplateFrets = frets };

    /// <inheritdoc />
    public ChartOperationStep WithTemplateIds(IReadOnlyDictionary<string, int> ids) =>
        this with { TemplateId = ids[ChordTemplateRefs.TemplateId], IntoTemplateId = ids[ChordTemplateRefs.IntoTemplateId] };

    /// <summary>The name of this step.</summary>
    public const string Name = "apply-containing-shape";

    /// <inheritdoc />
    public override string Op => Name;
}
