using Codes = DotCharter.Services.Editing.Proposals.ChartProposalRejectionCodes;

namespace DotCharter.Services.Editing.Proposals;

/// <summary>
///     Re-fret the notes and chords of <see cref="Span" /> for the same pitches with less hand movement, as Tools ▸ Refret
///     does over a selection (from the first sound in the span to the last).
/// </summary>
[ChartOperation("Re-fret the notes and chords in a range for the same pitches with less hand movement and stretch, as Tools ▸ Refret does over a selection. Refused when the refret keeps every note where it is.",
    Codes.Malformed, Codes.UnknownArrangement, Codes.StepFailed, Codes.NoChange)]
public sealed record RefretStep(ChordStepSpan Span) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "refret";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>
///     Turn the slide-in marks of the notes in <see cref="Span" /> into real slides (<see cref="SlideInConversion" />, the
///     Issues tab's I49 fix): each marked note gets a short start note a 16th earlier on its string, linked into it, with the
///     target's finger, and loses the mark.
/// </summary>
[ChartOperation("Turn the slide-in marks of the notes in a range into real slides: a start note a 16th earlier on the same string (two frets away, or from the previous hand position), linked into the note, same finger; the mark is cleared. Notes with no room, or on an open string, keep their mark.",
    Codes.Malformed, Codes.UnknownArrangement, Codes.StepFailed, Codes.NoChange)]
public sealed record SlideInToSlideStep(ChordStepSpan Span) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "slide-in-to-slide";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>
///     Double time over the beats <c>[Start, End)</c> (widened to whole measures), as the editor's Double time does over a
///     selection: the beats there are split in two and everything on them keeps its place in time.
/// </summary>
[ChartOperation("Double the tempo of the measures in a range (each beat there splits in two; notes keep their time), as the editor's Double time does over a selection.",
    Codes.Malformed, Codes.BeatMapLocked, Codes.NoChange)]
public sealed record DoubleTimeStep(FractionalPosition Start, FractionalPosition End) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "double-time";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>
///     Half time over the beats <c>[Start, End)</c> (widened to whole measures), as the editor's Half time does over a
///     selection: every two beats there become one and everything on them keeps its place in time.
/// </summary>
[ChartOperation("Halve the tempo of the measures in a range (every two beats there merge into one; notes keep their time), as the editor's Half time does over a selection.",
    Codes.Malformed, Codes.BeatMapLocked, Codes.NoChange)]
public sealed record HalfTimeStep(FractionalPosition Start, FractionalPosition End) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "half-time";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>
///     Hand shapes over the let-ring notes of <see cref="Span" />, as Tools ▸ Hand shapes from let ring does over a
///     selection. <see cref="Config" /> is the settings the spacing gap reads (the MCP server fills it in).
/// </summary>
[ChartOperation("Put hand shapes over the let-ring notes and chords in a range (one per held grip, skipping what a hand shape already covers), as Tools ▸ Hand shapes from let ring does over a selection.",
    Codes.Malformed, Codes.UnknownArrangement, Codes.StepFailed, Codes.NoChange)]
public sealed record HandShapesFromLetRingStep(ChordStepSpan Span, AppConfig? Config = null) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "hand-shapes-from-let-ring";

    /// <inheritdoc />
    public override string Op => Name;
}
