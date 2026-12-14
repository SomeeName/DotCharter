using DotCharter.Services.Editing.Maintenance;
using DotCharter.Services.Editing.Quality;
using DotCharter.Services.Export.Validation;

namespace DotCharter.Services.Editing.Proposals;

/// <summary>
///     Tools ▸ Fix chart over the whole project (<see cref="FixChartRunner" />): <see cref="FixChartGroups.Errors" /> is
///     Auto-fix arrangements, <see cref="FixChartGroups.Polish" /> is Improve chart, both run Errors first. The settings
///     and the audio length are the ones the menu would read; the MCP server fills them in, so Apply plans the same. With
///     <see cref="Findings" /> (the checks the menu uses) the Errors group ends, as the menu's does, with every fix the
///     Issues tab offers (<see cref="FindingFixPass" />; D110 stays, it needs listening).
/// </summary>
[ChartOperation("Tools > Fix chart over every arrangement: errors (Auto-fix arrangements, then every fix the Issues tab offers), polish (Improve chart) or both.",
    ChartProposalRejectionCodes.Malformed, ChartProposalRejectionCodes.NoChange)]
public sealed record FixChartStep(FixChartGroups Groups, AppConfig Config, double AudioLengthMs, ChartQualityReporter? Findings = null)
    : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "fix-chart";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>
///     The Fix beside an export finding on one arrangement (<see cref="Preparation.ExportFindingFixer" />): the auto-fix
///     pipeline, fret-hand positions filled in before a level's first anchor, or the certain structure (COUNT and END
///     phrases, <c>noguitar</c> over silences).
/// </summary>
[ChartOperation("An export finding's Fix on one arrangement: the auto-fix pipeline, fret-hand positions before the first anchor, or the certain structure.",
    ChartProposalRejectionCodes.Malformed, ChartProposalRejectionCodes.UnknownArrangement, ChartProposalRejectionCodes.StepFailed, ChartProposalRejectionCodes.NoChange)]
public sealed record ExportFixStep(ChartArrangementTarget Arrangement, ExportFixKind Fix) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "export-fix";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>Tools ▸ Hand shapes ▸ Generate hand shapes (arrangement): every chord no hand shape covers gets one, on every level.</summary>
[ChartOperation("Generate hand shapes (arrangement): a hand shape over every chord none covers, on every level.",
    ChartProposalRejectionCodes.UnknownArrangement, ChartProposalRejectionCodes.StepFailed, ChartProposalRejectionCodes.NoChange)]
public sealed record GenerateHandShapesStep(ChartArrangementTarget Arrangement) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "generate-hand-shapes";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>
///     Generate FHP for one arrangement: every level's anchors replaced by the generator's, and the chords whose fingering is
///     still the suggestion follow the hand, as the menu does.
/// </summary>
[ChartOperation("Generate FHP for one arrangement: every level's anchors replaced by the generator's.",
    ChartProposalRejectionCodes.UnknownArrangement, ChartProposalRejectionCodes.StepFailed, ChartProposalRejectionCodes.NoChange)]
public sealed record GenerateFhpStep(ChartArrangementTarget Arrangement) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "generate-fhp";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>
///     Generate difficulty levels (dynamic difficulty) for one arrangement: <see cref="Levels" /> levels made from its
///     hardest one, which stays as it is on top, as the Generate levels dialog does.
/// </summary>
[ChartOperation("Generate difficulty levels from the hardest level, as the Generate levels dialog does.",
    ChartProposalRejectionCodes.Malformed, ChartProposalRejectionCodes.UnknownArrangement, ChartProposalRejectionCodes.StepFailed)]
public sealed record GenerateLevelsStep(ChartArrangementTarget Arrangement, int Levels) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "generate-levels";

    /// <summary>The fewest levels a generation makes, the dialog's own limit.</summary>
    public const int MinLevels = 2;

    /// <summary>The most levels a generation makes, the dialog's own limit.</summary>
    public const int MaxLevels = 20;

    /// <inheritdoc />
    public override string Op => Name;
}
