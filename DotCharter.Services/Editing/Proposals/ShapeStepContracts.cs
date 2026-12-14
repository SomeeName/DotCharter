using DotCharter.Services.Editing.Fixing;
using DotCharter.Services.Editing.Maintenance;
using Codes = DotCharter.Services.Editing.Proposals.ChartProposalRejectionCodes;

namespace DotCharter.Services.Editing.Proposals;

/// <summary>
///     The two-fret fingering toggles (Notes ▸ 1·3 / 1·4 on power chords and on two-fret octaves): every grip of
///     <see cref="Pair" /> in the arrangement that is unfingered, <c>1·3</c> or <c>1·4</c> gets <see cref="Fingering" />,
///     or, when that is null, what one press of the toggle sets (<see cref="TwoFretPairFingering.Next" />).
/// </summary>
[ChartOperation("Set every power-chord or two-fret-octave grip of an arrangement to 1·3 or 1·4, or to what one press of the editor's toggle sets when no fingering is given.",
    Codes.UnknownArrangement, Codes.StepFailed, Codes.NoChange)]
public sealed record PairFingeringStep(ChartArrangementTarget Arrangement, TwoFretPair Pair, PairFingering? Fingering) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "pair-fingering";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>
///     A chord flag (split, only box, pass other notes) on every chord of the span: set to <see cref="On" />, or flipped
///     on each chord when that is null, as the editor's toggle does with the selected chords.
/// </summary>
[ChartOperation("Set or flip a chord flag (split, only box, pass other notes) on every chord in a range, as the editor's chord-flag toggles do.",
    Codes.Malformed, Codes.UnknownArrangement, Codes.StepFailed, Codes.NoChange)]
public sealed record ChordFlagStep(ChordStepSpan Span, ChordFlag Flag, bool? On) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "chord-flag";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>
///     Ghost gems (EOF's Ctrl+G): the notes and chords of the span become ghost gems of the hand shape over them, every
///     string of a chord included; with <see cref="Unghost" /> the hand shapes that start in the span give their ghosts
///     back to the grip.
/// </summary>
[ChartOperation("Turn the notes and chords in a range into ghost gems of the hand shape over them, or (unghost) give the ghosts of the hand shapes starting there back to the grip, as the editor's ghost-gem toggle does.",
    Codes.Malformed, Codes.UnknownArrangement, Codes.StepFailed, Codes.NoChange)]
public sealed record GhostGemsStep(ChordStepSpan Span, bool Unghost) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "ghost-gems";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>
///     Tapped harmonic: every single note of the span becomes a tapped natural harmonic, and the hand shape over it holds
///     a ghost gem <see cref="FretOffset" /> frets lower (the app's setting, the MCP server fills it in).
/// </summary>
[ChartOperation("Turn the single notes in a range into tapped harmonics held the app's set number of frets lower, as the editor's tapped-harmonic command does.",
    Codes.Malformed, Codes.UnknownArrangement, Codes.StepFailed, Codes.NoChange)]
public sealed record TappedHarmonicStep(ChordStepSpan Span, int FretOffset) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "tapped-harmonic";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>
///     Generate arpeggio from selection, with every note and chord of the span selected: one arpeggio hand shape over the
///     run (<c>HandShapeFromSelectionGenerator.Plan</c>), committed through the highway's drag-and-drop command as the
///     editor does. <see cref="Config" /> is the settings the spacing pass reads (the MCP server fills it in).
/// </summary>
[ChartOperation("Put one arpeggio hand shape over the notes and chords of a range, as the editor's Generate arpeggio from selection does.",
    Codes.Malformed, Codes.UnknownArrangement, Codes.StepFailed, Codes.NoChange)]
public sealed record GenerateArpeggioStep(ChordStepSpan Span, AppConfig Config) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "generate-arpeggio";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>
///     Accept suggested hand shapes as arpeggios: every dashed suggestion that holds a sound of the span becomes an arpeggio
///     bar (<c>HandShapeSuggestionAcceptor.PlanHolding</c>, the editor's verb).
/// </summary>
[ChartOperation("Accept the suggested hand shapes over the sounds of a range as arpeggio hand shapes, as the editor's Accept suggested as arpeggios does.",
    Codes.Malformed, Codes.UnknownArrangement, Codes.StepFailed, Codes.NoChange)]
public sealed record AcceptSuggestedArpeggiosStep(ChordStepSpan Span) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "accept-suggested-arpeggios";

    /// <inheritdoc />
    public override string Op => Name;
}
