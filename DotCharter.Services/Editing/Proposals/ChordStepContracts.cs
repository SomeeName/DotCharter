using Codes = DotCharter.Services.Editing.Proposals.ChartProposalRejectionCodes;

namespace DotCharter.Services.Editing.Proposals;

/// <summary>
///     Where a chord step works: one arrangement (index AND name), one level (an index into its levels, or null for the
///     hardest, <see cref="ChartLevels.Hardest" />) and the beats <c>[Start, End)</c>. The editor's verbs take the
///     selection; a step takes every sound of that level in the span instead.
/// </summary>
public sealed record ChordStepSpan(ChartArrangementTarget Arrangement, int? Level, FractionalPosition Start, FractionalPosition End);

/// <summary>
///     Convert to power chord (Notes ▸ Power chord, small or big): each onset of single notes in the span becomes a power
///     chord rooted on its lowest string that has room.
/// </summary>
[ChartOperation("Turn the single notes in a range into power chords (big: root, fifth and octave), as the editor's Power chord verb does.",
    Codes.Malformed, Codes.UnknownArrangement, Codes.StepFailed, Codes.NoChange)]
public sealed record PowerChordStep(ChordStepSpan Span, bool Big) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "power-chord";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>Merge into chords: single notes that share a position in the span become one chord.</summary>
[ChartOperation("Merge single notes that share a position in a range into one chord each, as the editor's Merge into chords verb does.",
    Codes.Malformed, Codes.UnknownArrangement, Codes.StepFailed, Codes.NoChange)]
public sealed record MergeIntoChordsStep(ChordStepSpan Span) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "merge-into-chords";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>Split chords into notes: every chord in the span becomes its single notes; hand shapes stay.</summary>
[ChartOperation("Split every chord in a range into its single notes (techniques kept, hand shapes stay), as the editor's Split chords verb does.",
    Codes.Malformed, Codes.UnknownArrangement, Codes.StepFailed, Codes.NoChange)]
public sealed record SplitChordsStep(ChordStepSpan Span) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "split-chords";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>
///     Muted strums to chord: muted single-note strums and fully fret-hand-muted chords on another grip in the span that
///     follow a chord become fret-hand-muted copies of it inside its hand shape (<see cref="ChordShapes.MutedStrumChords" />).
/// </summary>
[ChartOperation("Turn muted single-note strums and fully fret-hand-muted chords on another grip after a chord in a range into fret-hand-muted copies of that chord, as the editor's Muted strums to chord verb does.",
    Codes.Malformed, Codes.UnknownArrangement, Codes.StepFailed, Codes.NoChange)]
public sealed record MutedStrumsToChordsStep(ChordStepSpan Span) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "muted-strums-to-chords";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>
///     Remove double-stop chord names over the whole project (<see cref="Fixing.DoubleStopChordNames" />), as the menu
///     tool does: it always runs, and <see cref="KeepPowerChordNames" /> is the setting the menu reads (the MCP server
///     fills it in).
/// </summary>
[ChartOperation("Clear the chord name of every two-string shape in the project, as the editor's Remove double-stop chord names tool does (power chords keep theirs when the app's setting says so).",
    Codes.NoChange)]
public sealed record RemoveDoubleStopNamesStep(bool KeepPowerChordNames) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "remove-double-stop-names";

    /// <inheritdoc />
    public override string Op => Name;
}
