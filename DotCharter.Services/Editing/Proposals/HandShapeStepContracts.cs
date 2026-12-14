using Codes = DotCharter.Services.Editing.Proposals.ChartProposalRejectionCodes;

namespace DotCharter.Services.Editing.Proposals;

/// <summary>
///     Moves the start and / or the end of the hand shape that starts at <see cref="At" /> on a level, as resizing the bar
///     does (<c>HandShapeResize</c>: the span and the grip rebuilt from the sounds it now covers, one node).
///     <see cref="Config" /> is the settings the grip rebuild reads (the MCP server fills it in).
/// </summary>
[ChartOperation("Set the start and / or the end of the hand shape starting at a beat, as resizing the bar does; its grip follows the sounds it now covers.",
    Codes.UnknownArrangement, Codes.Malformed, Codes.UnknownHandShape, Codes.OffGrid, Codes.Conflict, Codes.NoChange, Codes.StepFailed)]
public sealed record SetHandShapeSpanStep(ChartArrangementTarget Arrangement, int? Level, FractionalPosition At,
    FractionalPosition? Start, FractionalPosition? End, AppConfig Config) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "set-hand-shape-span";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>
///     Splits the hand shape that starts at <see cref="At" /> at <see cref="SplitAt" />, which must lie strictly inside it, as
///     the editor's Split hand shape does: the head keeps its grip, the tail takes the grip of its own sounds.
/// </summary>
[ChartOperation("Split the hand shape starting at a beat at a later beat inside it, as the editor's Split hand shape does.",
    Codes.UnknownArrangement, Codes.Malformed, Codes.UnknownHandShape, Codes.OffGrid, Codes.NoChange, Codes.StepFailed)]
public sealed record SplitHandShapeStep(ChartArrangementTarget Arrangement, int? Level, FractionalPosition At, FractionalPosition SplitAt,
    AppConfig Config) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "split-hand-shape";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>
///     Joins the hand shape that starts at <see cref="At" /> with the next one on the level: one bar from the first start to
///     the later end, its grip rebuilt like a resize does, the second bar gone.
/// </summary>
[ChartOperation("Merge the hand shape starting at a beat with the next hand shape of the level into one bar.",
    Codes.UnknownArrangement, Codes.Malformed, Codes.UnknownHandShape, Codes.NoChange, Codes.StepFailed)]
public sealed record MergeHandShapesStep(ChartArrangementTarget Arrangement, int? Level, FractionalPosition At, AppConfig Config) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "merge-hand-shapes";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>Removes the hand shape that starts at <see cref="At" />; a grip no one uses any more goes with it.</summary>
[ChartOperation("Remove the hand shape starting at a beat; a chord template nothing uses any more goes too.",
    Codes.UnknownArrangement, Codes.Malformed, Codes.UnknownHandShape, Codes.StepFailed)]
public sealed record RemoveHandShapeStep(ChartArrangementTarget Arrangement, int? Level, FractionalPosition At) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "remove-hand-shape";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>
///     Generate hand shape from selection with every note and chord of the span held: one hand shape and its chord template
///     over the run (<c>HandShapeFromSelectionGenerator.Plan</c>), committed through the highway's drag-and-drop command as
///     the editor does.
/// </summary>
[ChartOperation("Make a grip (a hand shape and its chord template) from the notes and chords of a range, as the editor's Generate hand shape from selection does.",
    Codes.Malformed, Codes.UnknownArrangement, Codes.StepFailed, Codes.NoChange)]
public sealed record GenerateGripStep(ChordStepSpan Span, AppConfig Config) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "generate-grip";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>
///     Turns every arpeggio hand shape in <see cref="Span" /> (the one holding the beat when the span starts where it ends)
///     into normal grips: the bar splits where the grip changes, each part takes a normal template with the same frets and
///     fingers (an existing one when the chart has it), and the arpeggio template it leaves unused goes.
/// </summary>
[ChartOperation("Turn arpeggio hand shapes in a range (or the one at a beat) into normal grips, split where the grip changes; reuses a matching normal template.",
    Codes.Malformed, Codes.UnknownArrangement, Codes.StepFailed, Codes.NoChange)]
public sealed record ArpeggioToGripStep(ChordStepSpan Span, AppConfig Config) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "arpeggio-to-grip";

    /// <inheritdoc />
    public override string Op => Name;
}
