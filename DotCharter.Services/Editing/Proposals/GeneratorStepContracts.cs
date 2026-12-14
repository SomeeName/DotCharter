using DotCharter.Services.Editing.Quality;
using DotCharter.Services.Export.DynamicDifficulty;

namespace DotCharter.Services.Editing.Proposals;

/// <summary>
///     The Fix beside one finding on the Issues tab (<see cref="IssueFixPlanner" />, the same plan the inspector's fix menu
///     and Fix all use): E04 / I46 re-finger, widen or move the anchor, the hand-shape gap and the other trims, a snap onto
///     the grid, a tone change moved off a note. The finding is named as <c>get_findings</c> lists it: its code, its time
///     rounded to 0.1 ms and, when given, its level. <see cref="Alternative" /> takes the second button (the anchor fix
///     beside a re-fingering). <see cref="Findings" /> is the app's quality report, filled in by the MCP server, so the
///     step finds what <c>get_findings</c> showed.
/// </summary>
[ChartOperation("The Fix beside one Issues-tab finding, named by code, time and level as get_findings lists it: re-finger, widen or move the anchor (alternative), trim a hand shape gap, snap, move a tone change.",
    ChartProposalRejectionCodes.Malformed, ChartProposalRejectionCodes.UnknownArrangement, ChartProposalRejectionCodes.StepFailed)]
public sealed record FixFindingStep(ChartArrangementTarget Arrangement, string Code, double Ms, int? Level, bool Alternative,
    ChartQualityReporter Findings) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "fix-finding";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>
///     The Fix of every finding of one code in one arrangement, in one step: each finding <c>get_findings</c> lists
///     with <see cref="Code" />, on any level, whose time falls in <see cref="From" /> to <see cref="To" /> (both left out:
///     the whole arrangement), gets the Issues tab's default Fix (<see cref="IssueFixPlanner.Default" />), planned in time
///     order on the chart as the earlier fixes left it. A finding with no fix is passed over; the step is refused when none
///     has one. <see cref="Findings" /> is the app's quality report, filled in by the MCP server.
/// </summary>
[ChartOperation("The Fix of every finding of one code in one arrangement, optionally only in a range of measures, as one step: what fixFinding does for each of them.",
    ChartProposalRejectionCodes.Malformed, ChartProposalRejectionCodes.UnknownArrangement, ChartProposalRejectionCodes.StepFailed,
    ChartProposalRejectionCodes.NoChange)]
public sealed record FixAllStep(ChartArrangementTarget Arrangement, string Code, FractionalPosition? From, FractionalPosition? To,
    ChartQualityReporter Findings) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "fix-all";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>
///     The chord template panel's Generate fingerings over one arrangement (<see cref="ChordShapes.ChordTemplateFingeringBackfill" />):
///     every chord and hand shape without a template gets one, every template that needs fingers gets them, every empty
///     name is filled in <see cref="NamingStyle" /> (the app's setting, filled in by the MCP server). A name or fingering
///     the charter wrote, and a pinned grip, stay as they are.
/// </summary>
[ChartOperation("Generate fingerings (chord template panel): templates for untemplated chords and hand shapes, fingers and empty names for every template that needs them.",
    ChartProposalRejectionCodes.UnknownArrangement, ChartProposalRejectionCodes.StepFailed, ChartProposalRejectionCodes.NoChange)]
public sealed record GenerateFingeringsStep(ChartArrangementTarget Arrangement, ChordNamingStyle NamingStyle) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "generate-fingerings";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>
///     Generate FHP for a selection, with every note and chord of the span selected: the anchors from the first sound's
///     start to the last sound's end on that level replaced by the generator's, as the selection verb does
///     (<see cref="Maintenance.FhpGenerationCommands" />).
/// </summary>
[ChartOperation("Generate FHP for the notes and chords of a measure range on one level, as Generate FHP for a selection does.",
    ChartProposalRejectionCodes.Malformed, ChartProposalRejectionCodes.UnknownArrangement, ChartProposalRejectionCodes.StepFailed,
    ChartProposalRejectionCodes.NoChange)]
public sealed record GenerateFhpRangeStep(ChordStepSpan Span) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "generate-fhp-range";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>
///     Apply DLC Builder fixes to one arrangement: what every Rocksmith export runs on its copy (the structure for a chart
///     without one, DLC Builder's fixes and its difficulty levels), put into the project. <see cref="Steps" /> and
///     <see cref="AudioLengthMs" /> are the ones the menu reads, filled in by the MCP server.
/// </summary>
[ChartOperation("Apply DLC Builder fixes to one arrangement: the export's own fixes and difficulty levels, put into the project.",
    ChartProposalRejectionCodes.Malformed, ChartProposalRejectionCodes.UnknownArrangement, ChartProposalRejectionCodes.StepFailed,
    ChartProposalRejectionCodes.NoChange)]
public sealed record DlcBuilderFixesStep(ChartArrangementTarget Arrangement, DlcBuilderSteps Steps, double AudioLengthMs) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "dlc-builder-fixes";

    /// <inheritdoc />
    public override string Op => Name;
}
