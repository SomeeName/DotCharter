using DotCharter.Services.Editing.Tempo.RecordingAlignment;
using Codes = DotCharter.Services.Editing.Proposals.ChartProposalRejectionCodes;

namespace DotCharter.Services.Editing.Proposals;

/// <summary>
///     Tempo map ▸ Align beat grid to notes: the whole grid moves by <see cref="OffsetMs" />, or by the dialog's own
///     suggestion when it is null, and every note keeps its time.
/// </summary>
[ChartOperation("Move the whole beat grid onto the notes, as Tempo map ▸ Align beat grid to notes does: by offsetMs, or by the move the dialog suggests when it is left out; every note keeps its time.",
    Codes.Malformed, Codes.BeatMapLocked, Codes.NoEstimate, Codes.BeforeZero, Codes.TempoRange, Codes.NoChange, Codes.StepFailed)]
public sealed record AlignBeatGridStep(double? OffsetMs) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "align-beat-grid";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>
///     Tempo map ▸ Estimate BPM ▸ Apply: <see cref="Bpm" /> goes on the beat nearest <see cref="FromMs" /> and runs to the
///     next anchor. <see cref="Config" /> is the settings the chart's spacing reads (the MCP server fills it in).
/// </summary>
[ChartOperation("Set a tempo from the beat nearest fromMs up to the next anchor, as Tempo map ▸ Estimate BPM ▸ Apply does with the estimate, its half or its double.",
    Codes.Malformed, Codes.BeatMapLocked, Codes.TempoRange, Codes.NoChange, Codes.StepFailed)]
public sealed record ApplyBpmEstimateStep(double Bpm, double FromMs, AppConfig? Config = null) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "apply-bpm-estimate";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>
///     Tempo map ▸ Fit the tab's tempo to the recording ▸ Apply: the beat grid of <see cref="Proposal" /> (an analysis the
///     MCP server holds) with the sections in <see cref="Sections" />, or the ones the dialog ticks when it is null.
/// </summary>
[ChartOperation("Fit the beat grid to the recording with an analysis read from get_recording_alignment, as Tempo map ▸ Fit the tab's tempo to the recording ▸ Apply does, with the sections it names or the ones the dialog ticks.",
    Codes.Malformed, Codes.BeatMapLocked, Codes.AlignmentStale, Codes.NoChange, Codes.StepFailed)]
public sealed record AlignToRecordingStep(RecordingAlignmentProposal Proposal, IReadOnlyList<int>? Sections, AppConfig? Config = null)
    : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "align-to-recording";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>Tempo map ▸ Lock beat map: <see cref="Locked" /> true locks the grid against every tempo-map edit, false unlocks it.</summary>
[ChartOperation("Lock or unlock the beat map, as Tempo map ▸ Lock beat map does; a locked map refuses every grid step.",
    Codes.NoChange)]
public sealed record LockBeatMapStep(bool Locked) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "lock-beat-map";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>
///     Tempo map ▸ Start &amp; end ▸ Default start silence: the silence a new project gets at its start. It is an app
///     setting, not chart data; <see cref="Settings" /> is where it is kept (the MCP server fills it in).
/// </summary>
[ChartOperation("Set the silence new projects get at their start, 0 to 600 s, as Tempo map ▸ Start & end ▸ Default start silence does; an app setting, the open chart does not change.",
    Codes.SilenceRange, Codes.NoChange, Codes.StepFailed)]
public sealed record SetDefaultStartSilenceStep(double Seconds, IConfigurationService? Settings = null) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "set-default-start-silence";

    /// <inheritdoc />
    public override string Op => Name;
}
