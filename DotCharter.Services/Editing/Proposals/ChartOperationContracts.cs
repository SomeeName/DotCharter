using DotCharter.Services.State;

namespace DotCharter.Services.Editing.Proposals;

/// <summary>An arrangement a chart step names: its index AND its name, so a renamed or moved arrangement never matches.</summary>
public sealed record ChartArrangementTarget(int Index, string Name)
{
    /// <summary>The arrangement of <paramref name="project" /> this names, or null when index and name do not meet.</summary>
    public Arrangement? Resolve(ChartProject project) =>
        Index >= 0 && Index < project.Arrangements.Count &&
        string.Equals(project.Arrangements[Index].Name, Name, StringComparison.Ordinal)
            ? project.Arrangements[Index]
            : null;
}

/// <summary>
///     One step of a chart-steps proposal. Each concrete step is one entry of the allow-list
///     (<see cref="ChartOperationRegistry" />) and names every target itself.
/// </summary>
public abstract record ChartOperationStep
{
    /// <summary>The step's stable name, as a client and the log see it ("copy-structure").</summary>
    public abstract string Op { get; }
}

/// <summary>
///     Copies the sections and phrases of <see cref="From" /> onto <see cref="To" />: a merge, never a replace. With
///     <see cref="EmptyPhrasesNoguitar" /> a phrase of <see cref="To" /> that then has no notes is named <c>noguitar</c>;
///     with <see cref="RestateAnchors" /> each phrase start of <see cref="To" /> with notes and no FHP anchor of its own
///     gets a copy of the anchor in force there, on every level. With <see cref="FitToTarget" /> the copied markers are
///     fitted to the notes of <see cref="To" />: a noguitar marker over its notes gets the name of the section or phrase
///     before it (or <c>transition</c>), and a marker that would cut a ringing note moves to the next bar line; every
///     change is reported.
/// </summary>
[ChartOperation("Copy the sections and phrases of one arrangement onto another, as Copy structure to other arrangements does; emptyPhrasesNoguitar names the phrases left with no notes noguitar, restateAnchors repeats the FHP anchor in force at each phrase start that has none.",
    ChartProposalRejectionCodes.UnknownArrangement, ChartProposalRejectionCodes.StepFailed)]
public sealed record CopyStructureStep(ChartArrangementTarget From, ChartArrangementTarget To) : ChartOperationStep
{
    /// <summary>Phrases of the target with no notes after the copy are named <c>noguitar</c> (COUNT and END stay).</summary>
    public bool EmptyPhrasesNoguitar { get; init; }

    /// <summary>The anchor in force is restated at each phrase start of the target that plays something and has none.</summary>
    public bool RestateAnchors { get; init; }

    /// <summary>The copied markers are fitted to the target's notes (see the step's remarks); every change is reported.</summary>
    public bool FitToTarget { get; init; }

    /// <summary>
    ///     Not null: with <see cref="FitToTarget" />, a hand shape held across a phrase marker the fit moved is split at its new place on
    ///     every level, with these settings (the MCP server fills them in), as <see cref="AddPhraseStep.SplitHandShapes" /> does.
    /// </summary>
    public AppConfig? SplitHandShapes { get; init; }

    /// <summary>The name of this step.</summary>
    public const string Name = "copy-structure";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>
///     Carries the charting work of <see cref="From" /> onto <see cref="To" /> wherever the two play the same sound, as
///     "Copy edits to another arrangement" does (<see cref="Sync.ArrangementSoundSync" />): techniques, chord fingerings, hand shapes and FHP
///     anchors, matched by pitch when the strings or the tuning differ. It overwrites what the target charted differently
///     there, and its easier levels are made again from the hardest one. <see cref="Features" /> picks which kinds of work
///     are copied (null = all), and <see cref="FromMeasure" /> to <see cref="ToMeasure" /> (1-based, both included; either
///     left out = the start or the end of the song) where (<see cref="Sync.ArrangementSyncOptions" />).
/// </summary>
[ChartOperation("Copy the charting edits of one arrangement onto another wherever both play the same sound, as Copy edits to another arrangement does; optionally only some kinds of edit or a range of measures.",
    ChartProposalRejectionCodes.UnknownArrangement, ChartProposalRejectionCodes.ArrangementMismatch, ChartProposalRejectionCodes.StepFailed, ChartProposalRejectionCodes.NoChange)]
public sealed record CopyEditsStep(
    ChartArrangementTarget From,
    ChartArrangementTarget To,
    Sync.ArrangementSyncFeatures? Features = null,
    int? FromMeasure = null,
    int? ToMeasure = null) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "copy-edits";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>
///     Moves the whole beat grid while every note keeps its time (<see cref="Tempo.BeatGridShift" />, the "Start M1 at"
///     move): by <see cref="OffsetMs" />, or so that the current measure 1 starts at <see cref="FirstMeasureAtMs" />. Exactly one
///     is set. Moving later adds bars in front where the first notes need a grid.
/// </summary>
[ChartOperation("Move the whole beat grid by an offset or so measure 1 starts at a time; every note keeps its time.",
    ChartProposalRejectionCodes.Malformed, ChartProposalRejectionCodes.BeatMapLocked, ChartProposalRejectionCodes.BeforeZero, ChartProposalRejectionCodes.TempoRange, ChartProposalRejectionCodes.NoChange, ChartProposalRejectionCodes.StepFailed)]
public sealed record MoveBeatGridStep(double? OffsetMs, double? FirstMeasureAtMs) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "move-grid";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>
///     Adds whole measures before the first beat (the chart keeps its times, <see cref="Tempo.TempoMapBeats.PrependBeats" />)
///     or after the last one (<see cref="Tempo.TempoMapBeats.AppendMeasures(ChartProject, int)" />), as Tempo map ▸ Add measures does.
/// </summary>
[ChartOperation("Add whole measures before the first beat or after the last, as Tempo map > Add measures does.",
    ChartProposalRejectionCodes.Malformed, ChartProposalRejectionCodes.BeatMapLocked, ChartProposalRejectionCodes.BeforeZero, ChartProposalRejectionCodes.TempoRange, ChartProposalRejectionCodes.NoChange, ChartProposalRejectionCodes.StepFailed)]
public sealed record AddMeasuresStep(int Count, bool AtStart) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "add-measures";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>
///     Sets the tempo of measures <see cref="FromMeasure" /> to <see cref="ToMeasure" /> (1-based, inclusive). The beats
///     after the range keep their spacing and the chart follows the beats, as a tempo edit in the editor does.
/// </summary>
[ChartOperation("Set the tempo of a range of measures; the beats after keep their spacing and the chart follows the beats.",
    ChartProposalRejectionCodes.BeatMapLocked, ChartProposalRejectionCodes.TempoRange, ChartProposalRejectionCodes.BeforeZero, ChartProposalRejectionCodes.NoChange, ChartProposalRejectionCodes.StepFailed)]
public sealed record SetMeasureTempoStep(int FromMeasure, int ToMeasure, double Bpm) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "set-tempo";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>
///     Tempo map ▸ Add silence: <see cref="Seconds" /> of silence padded onto the song and its stems, at the start (the chart
///     moves later with the music) or at the end (nothing moves). While the proposal waits only the chart's move is planned;
///     no file is written. On Apply the menu's own command pads the audio first (<see cref="ChartProposalHost.ApplyAsync" />),
///     and the steps after it run once it has finished. It may only be the first step.
/// </summary>
[ChartOperation("Pad silence onto the song at the start or the end, as Tempo map > Add silence does; only as the first step, padded on Apply.",
    ChartProposalRejectionCodes.SilenceRange, ChartProposalRejectionCodes.StepFailed)]
public sealed record AddSilenceStep(double Seconds, bool AtStart) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "add-silence";

    /// <summary>The most silence one step adds, the menu dialog's own limit.</summary>
    public const double MaxSeconds = 600.0;

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>
///     What one step plans on a project: an action that has NOT run yet and how many things it changes, or why it cannot
///     run. Exactly one of <see cref="Action" /> and <see cref="Rejection" /> is set.
/// </summary>
public sealed record ChartOperationStepPlan(IChartAction? Action, int Changes, ChartProposalRejection? Rejection)
{
    /// <summary>
    ///     Where a chart time before this step lands after it, for a step that moves the chart in time (a tempo change,
    ///     an inserted or removed measure, silence at the start); null when every chart time stays where it was. The rule
    ///     gate moves the findings the chart already had through it (<see cref="ChartGridTimeMap" />).
    /// </summary>
    public Func<double, double>? MapMs { get; init; }

    /// <summary>What the step changed that its count does not say, one line each (a marker it moved or renamed to fit); empty when nothing.</summary>
    public IReadOnlyList<string> Notes { get; init; } = [];

    /// <summary>A step that cannot run, with its code and reason.</summary>
    public static ChartOperationStepPlan Refused(string code, string reason) => new(null, 0, new ChartProposalRejection(code, reason));
}

/// <summary>
///     The planner of one allow-listed step. It wraps one existing pure entry point and must plan the same on two equal
///     projects (the determinism test): no clock, no selection, no playhead, no dialog, no audio.
/// </summary>
public interface IChartOperationStepPlanner
{
    /// <summary>The step type it plans.</summary>
    Type StepType { get; }

    /// <summary>Plans <paramref name="step" /> on <paramref name="project" />, leaving the project as it was.</summary>
    ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step);
}

/// <summary>A whole proposal planned: the steps as one composite (not run yet) and how many things they change.</summary>
public sealed record ChartOperationPlan(CompositeAction Action, int Changes)
{
    /// <summary>Every step's <see cref="ChartOperationStepPlan.Notes" />, each line led by its step.</summary>
    public IReadOnlyList<string> Notes { get; init; } = [];

    /// <summary>Every step's <see cref="ChartOperationStepPlan.MapMs" /> in order; null when no step moves the chart in time.</summary>
    public Func<double, double>? MapMs { get; init; }

    /// <summary>The chart findings that are there now and gone after the steps (empty when none).</summary>
    public IReadOnlyList<ClearedFinding> Cleared { get; init; } = [];
}

/// <summary>A chart finding a proposal would clear: its code, its place on the chart now (null when it has none) and its text.</summary>
public sealed record ClearedFinding(string Code, FractionalPosition? At, string Message);

/// <summary>
///     A held chart-steps proposal: its steps, the project revision it was checked against and, for steps that work in
///     one place, where that is and what the chart held there (<see cref="Footprint" />; null = the whole project).
/// </summary>
public sealed record HeldChartOperations(long ProjectRevision, IReadOnlyList<ChartOperationStep> Steps)
{
    public ChartOperationFootprint? Footprint { get; init; }

    /// <summary>
    ///     Each step's own footprint, in step order (null for a step on the whole project), so a stale proposal can name the
    ///     steps whose spot changed (<see cref="ChartProposalConflicts" />); null when none was taken.
    /// </summary>
    public IReadOnlyList<ChartStepFootprint?>? StepFootprints { get; init; }

    /// <summary>
    ///     When <see cref="Footprint" /> is null because a step works on more than one spot: the parts of the project the
    ///     steps declare (<see cref="ChartProjectPartsFootprint" />); null when a step declares none, so any change makes it stale.
    /// </summary>
    public ChartProjectPartsFootprint? ProjectFootprint { get; init; }

    /// <summary>The song audio's length the steps were checked with (<see cref="ChartProposalRequest.AudioLengthMs" />), so
    ///     Apply checks them again the same way.</summary>
    public double? AudioLengthMs { get; init; }

    /// <summary>The chart findings these steps would clear, from the check that looks for added ones.</summary>
    public IReadOnlyList<ClearedFinding> Cleared { get; init; } = [];
}

/// <summary>
///     What a step does and the refusals its planner gives, written on the step type itself so the operation list a
///     client reads (<see cref="ChartOperationRegistry.Describe" />) is made from the registry and cannot drift from it.
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class ChartOperationAttribute(string description, params string[] refusals) : Attribute
{
    /// <summary>One plain English sentence: what the step does and which editor tool it is.</summary>
    public string Description { get; } = description;

    /// <summary>The <see cref="ChartProposalRejectionCodes" /> this step's planner may refuse with.</summary>
    public IReadOnlyList<string> Refusals { get; } = refusals;
}

/// <summary>One allow-listed step as a client sees it: its name, its type, what it does and how it may be refused.</summary>
public sealed record ChartOperationInfo(string Op, Type StepType, string Description, IReadOnlyList<string> Refusals);
