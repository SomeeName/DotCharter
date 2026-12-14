using DotCharter.Services.Editing.Fixing;
using DotCharter.Services.Editing.Maintenance;
using DotCharter.Services.Editing.Proposals;

namespace DotCharter.Mcp.Tools;

// The chord conversions and grip verbs of propose_steps: power chords, merge and split, chord flags, ghost gems, arpeggios.

/// <summary>The fields of <see cref="OperationStepOp.PowerChord" /> and its planner.</summary>
internal sealed record PowerChordStepArg(
    ArrangementRef? Arrangement = null,
    int? Level = null,
    int? FromMeasure = null,
    int? ToMeasure = null,
    bool? Big = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new PowerChordStep(McpStepReads.Span(c.Grid, Arrangement, Level, FromMeasure, ToMeasure), McpStepReads.Need(Big, "big"));
}

/// <summary>The fields of <see cref="OperationStepOp.MergeIntoChords" /> and its planner.</summary>
internal sealed record MergeIntoChordsStepArg(
    ArrangementRef? Arrangement = null,
    int? Level = null,
    int? FromMeasure = null,
    int? ToMeasure = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new MergeIntoChordsStep(McpStepReads.Span(c.Grid, Arrangement, Level, FromMeasure, ToMeasure));
}

/// <summary>The fields of <see cref="OperationStepOp.SplitChords" /> and its planner.</summary>
internal sealed record SplitChordsStepArg(
    ArrangementRef? Arrangement = null,
    int? Level = null,
    int? FromMeasure = null,
    int? ToMeasure = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new SplitChordsStep(McpStepReads.Span(c.Grid, Arrangement, Level, FromMeasure, ToMeasure));
}

/// <summary>The fields of <see cref="OperationStepOp.MutedStrumsToChords" /> and its planner.</summary>
internal sealed record MutedStrumsToChordsStepArg(
    ArrangementRef? Arrangement = null,
    int? Level = null,
    int? FromMeasure = null,
    int? ToMeasure = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new MutedStrumsToChordsStep(McpStepReads.Span(c.Grid, Arrangement, Level, FromMeasure, ToMeasure));
}

/// <summary>The fields of <see cref="OperationStepOp.RemoveDoubleStopNames" /> and its planner.</summary>
internal sealed record RemoveDoubleStopNamesStepArg : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new RemoveDoubleStopNamesStep(c.Config().KeepPowerChordNames);
}

/// <summary>The fields of <see cref="OperationStepOp.PairFingering" /> and its planner.</summary>
internal sealed record PairFingeringStepArg(
    ArrangementRef? Arrangement = null,
    PairArg? Pair = null,
    PairFingeringArg? Fingering = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new PairFingeringStep(McpStepReads.Target(McpStepReads.Need(Arrangement, "arrangement")),
            McpStepReads.Need(Pair, "pair") == PairArg.PowerChord ? TwoFretPair.PowerChord : TwoFretPair.TwoFretOctave,
            Fingering is { } fingering ? fingering == PairFingeringArg.IndexRing ? PairFingering.IndexRing : PairFingering.IndexPinky : null);
}

/// <summary>The fields of <see cref="OperationStepOp.ChordFlag" /> and its planner.</summary>
internal sealed record ChordFlagStepArg(
    ArrangementRef? Arrangement = null,
    int? Level = null,
    int? FromMeasure = null,
    int? ToMeasure = null,
    ChordFlagArg? Flag = null,
    bool? On = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new ChordFlagStep(McpStepReads.Span(c.Grid, Arrangement, Level, FromMeasure, ToMeasure), McpStepReads.Need(Flag, "flag") switch
        {
            ChordFlagArg.Split => ChordFlag.SplitIntoNotes,
            ChordFlagArg.OnlyBox => ChordFlag.OnlyBox,
            _ => ChordFlag.PassOtherNotes
        }, On);
}

/// <summary>The fields of <see cref="OperationStepOp.GhostGems" /> and its planner.</summary>
internal sealed record GhostGemsStepArg(
    ArrangementRef? Arrangement = null,
    int? Level = null,
    int? FromMeasure = null,
    int? ToMeasure = null,
    bool? Unghost = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new GhostGemsStep(McpStepReads.Span(c.Grid, Arrangement, Level, FromMeasure, ToMeasure), Unghost ?? false);
}

/// <summary>The fields of <see cref="OperationStepOp.TappedHarmonic" /> and its planner.</summary>
internal sealed record TappedHarmonicStepArg(
    ArrangementRef? Arrangement = null,
    int? Level = null,
    int? FromMeasure = null,
    int? ToMeasure = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new TappedHarmonicStep(McpStepReads.Span(c.Grid, Arrangement, Level, FromMeasure, ToMeasure), c.Config().TappedHarmonicFretOffset);
}

/// <summary>The fields of <see cref="OperationStepOp.GenerateArpeggio" /> and its planner.</summary>
internal sealed record GenerateArpeggioStepArg(
    ArrangementRef? Arrangement = null,
    int? Level = null,
    int? FromMeasure = null,
    int? ToMeasure = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new GenerateArpeggioStep(McpStepReads.Span(c.Grid, Arrangement, Level, FromMeasure, ToMeasure), c.Config());
}

/// <summary>The fields of <see cref="OperationStepOp.AcceptSuggestedArpeggios" /> and its planner.</summary>
internal sealed record AcceptSuggestedArpeggiosStepArg(
    ArrangementRef? Arrangement = null,
    int? Level = null,
    int? FromMeasure = null,
    int? ToMeasure = null) : ChartStepArg
{
    /// <inheritdoc />
    public override ChartOperationStep Plan(McpStepContext c) =>
        new AcceptSuggestedArpeggiosStep(McpStepReads.Span(c.Grid, Arrangement, Level, FromMeasure, ToMeasure));
}
