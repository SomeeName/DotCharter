using Codes = DotCharter.Services.Editing.Proposals.ChartProposalRejectionCodes;

namespace DotCharter.Services.Editing.Proposals;

/// <summary>
///     Drags one beat to <see cref="ToMs" />, as the editor's beat drag does (<see cref="Tempo.TempoMapRecalculator" />):
///     the beat becomes an anchor, the beats between it and the anchors around it are spaced evenly and the chart follows
///     the beats. <see cref="Beat" /> is the beat's 0-based index in the grid. A time outside what the drag allows is refused.
/// </summary>
[ChartOperation("Move one beat to a time, as dragging a beat does: it becomes an anchor and the beats up to the anchors around it are spaced evenly.",
    Codes.Malformed, Codes.BeatMapLocked, Codes.OffGrid, Codes.BeforeZero, Codes.TempoRange, Codes.NoChange, Codes.StepFailed)]
public sealed record MoveBeatStep(int Beat, double ToMs, AppConfig Config) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "move-beat";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>
///     The Beat dialog's Save on one beat (<see cref="Tempo.BeatPropertiesEdit" />): its tempo from that beat on, its time
///     signature up to the next beat with another signature, and whether it is an anchor. A field left null keeps the beat's
///     own value. The tempo point fields are the tempo lane's: <see cref="Progressive" /> glides into the next
///     tempo point, <see cref="KeepLaterBeats" /> keeps the next point and everything after it where they are, and
///     <see cref="DeleteTempoPoint" /> removes the point (<see cref="Tempo.TempoLaneEdit" />).
/// </summary>
[ChartOperation("Set the tempo and time signature from one beat on, or its anchor flag, as the Beat dialog does.",
    Codes.Malformed, Codes.BeatMapLocked, Codes.OffGrid, Codes.BeforeZero, Codes.TempoRange, Codes.NoChange, Codes.StepFailed)]
public sealed record SetBeatStep(int Beat, double? Bpm, int? BeatsInMeasure, int? NoteDenominator, bool? Anchor, AppConfig Config,
    bool? Progressive = null, bool KeepLaterBeats = false, bool DeleteTempoPoint = false)
    : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "set-beat";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>Tempo map > Insert beat at <see cref="Beat" /> (0-based): the chart from there on moves one beat later, the bar grows by a beat.</summary>
[ChartOperation("Insert a beat before a beat, as Tempo map > Insert beat does; that bar is one beat longer and the chart after it moves a beat later.",
    Codes.BeatMapLocked, Codes.OffGrid, Codes.TempoRange, Codes.StepFailed)]
public sealed record InsertBeatStep(int Beat) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "insert-beat";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>Tempo map > Remove beat at <see cref="Beat" /> (0-based): what sits on it is deleted, the chart after it moves a beat earlier.</summary>
[ChartOperation("Remove a beat, as Tempo map > Remove beat does; what starts on it is deleted, that bar is one beat shorter and the chart after it moves a beat earlier.",
    Codes.BeatMapLocked, Codes.OffGrid, Codes.TempoRange, Codes.StepFailed)]
public sealed record RemoveBeatStep(int Beat) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "remove-beat";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>
///     Tempo map > Tempo ramp (<see cref="Tempo.TempoRampEdit" />): an accelerando or ritardando from beat
///     <see cref="StartBeat" /> to beat <see cref="EndBeat" /> (0-based), ending at <see cref="Bpm" />. Each beat between gets
///     its own tempo, linear over the music, and the beats after the end play at <see cref="Bpm" />. The ramp starts at
///     <see cref="StartBpm" /> when one is given, otherwise at the tempo already on the start beat.
/// </summary>
[ChartOperation("Speed up or slow down evenly from one beat to another, ending at a tempo, as Tempo map > Tempo ramp does.",
    Codes.Malformed, Codes.BeatMapLocked, Codes.OffGrid, Codes.TempoRange, Codes.NoChange, Codes.StepFailed)]
public sealed record TempoRampStep(int StartBeat, int EndBeat, double Bpm, AppConfig Config, double? StartBpm = null)
    : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "tempo-ramp";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>
///     Beat > Fermata (<see cref="Tempo.FermataEdit" />): holds beat <see cref="Beat" /> (0-based) <see cref="ExtraMs" />
///     longer, or <see cref="Factor" /> times as long (one of the two), and marks it. The later beats move with it, or, with <see cref="KeepLaterBeatsInPlace" />, stay from the next
///     anchor or bar line on while the beats before that close up.
/// </summary>
[ChartOperation("Hold one beat longer (a fermata), as the beat's right-click Fermata does; the later beats move, or stay in place from the next anchor or bar line.",
    Codes.Malformed, Codes.BeatMapLocked, Codes.OffGrid, Codes.TempoRange, Codes.StepFailed)]
public sealed record FermataStep(int Beat, double? ExtraMs, double? Factor, bool KeepLaterBeatsInPlace, AppConfig Config) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "fermata";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>
///     Tempo map > Anchor every measure (<see cref="Tempo.BeatAnchorEdit" />): the first beat of each measure from
///     <see cref="FromMeasure" /> to <see cref="ToMeasure" /> (1-based, inclusive; left out, the first or last measure)
///     becomes an anchor. Anchors already there stay; no beat moves and no tempo changes.
/// </summary>
[ChartOperation("Make the first beat of every measure an anchor, as Tempo map > Anchor every measure does; no beat moves.",
    Codes.BeatMapLocked, Codes.NoChange, Codes.StepFailed)]
public sealed record AnchorMeasuresStep(int? FromMeasure = null, int? ToMeasure = null) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "anchor-measures";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>
///     Tempo map > Remove all anchors (<see cref="Tempo.BeatAnchorEdit" />): every beat from <see cref="FromMeasure" /> to
///     <see cref="ToMeasure" /> (1-based, inclusive; both left out, the whole grid) loses its anchor flag, mid-measure and
///     fermata anchors too. No beat moves and no tempo changes.
/// </summary>
[ChartOperation("Clear the anchor flag of every beat, as Tempo map > Remove all anchors does; no beat moves.",
    Codes.BeatMapLocked, Codes.NoChange, Codes.StepFailed)]
public sealed record ClearAnchorsStep(int? FromMeasure = null, int? ToMeasure = null) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "clear-anchors";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>
///     Tempo map > Insert measures at playhead with the playhead in <see cref="BeforeMeasure" /> (1-based): <see cref="Count" />
///     bars of that bar's signature and beat spacing go in before it, and the chart from there on moves with it.
/// </summary>
[ChartOperation("Insert whole measures before a measure, at its signature and beat spacing, as Tempo map > Insert measures does.",
    Codes.Malformed, Codes.BeatMapLocked, Codes.TempoRange, Codes.StepFailed)]
public sealed record InsertMeasuresStep(int BeforeMeasure, int Count) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "insert-measures";

    /// <summary>The most measures one step may insert.</summary>
    public const int MaxMeasures = 1000;

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>
///     Removes measures <see cref="FromMeasure" /> to <see cref="ToMeasure" /> (1-based, inclusive) beat by beat with
///     Tempo map > Remove beat: what starts on them is deleted and the chart after them moves back by their beats.
/// </summary>
[ChartOperation("Remove whole measures, beat by beat as Tempo map > Remove beat does; what starts in them is deleted and the chart after them moves earlier.",
    Codes.BeatMapLocked, Codes.TempoRange, Codes.StepFailed)]
public sealed record RemoveMeasuresStep(int FromMeasure, int ToMeasure) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "remove-measures";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>Tools > Squash levels on one arrangement: every level folds into the hardest one, as the menu does.</summary>
[ChartOperation("Squash every difficulty level of an arrangement into one, as Tools > Squash levels does.",
    Codes.UnknownArrangement, Codes.NoChange, Codes.StepFailed)]
public sealed record SquashLevelsStep(ChartArrangementTarget Arrangement) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "squash-levels";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>
///     Replaces level <see cref="ToLevel" /> of an arrangement with a copy of level <see cref="FromLevel" /> (both 0-based,
///     as get_project counts them): notes, chords, anchors, hand shapes and mutes. The target keeps its difficulty number.
/// </summary>
[ChartOperation("Replace one difficulty level of an arrangement with a copy of another: notes, chords, anchors, hand shapes and mutes.",
    Codes.UnknownArrangement, Codes.NoChange, Codes.StepFailed)]
public sealed record CopyLevelStep(ChartArrangementTarget Arrangement, int FromLevel, int ToLevel) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "copy-level";

    /// <inheritdoc />
    public override string Op => Name;
}
