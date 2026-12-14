using DotCharter.Services.Editing.Arrangements;
using DotCharter.Services.Editing.Fingering;
using DotCharter.Services.Editing.Maintenance;
using DotCharter.Services.Editing.Refret;
using Codes = DotCharter.Services.Editing.Proposals.ChartProposalRejectionCodes;

namespace DotCharter.Services.Editing.Proposals;

/// <summary>
///     The <see cref="SetArrangementSettingsStep" /> on the allow-list: the arrangement settings dialog's Save. The
///     dialog's fields as it opens them (<see cref="ArrangementSettingsEdit.Fields" />), the step's changes over them,
///     written by <see cref="ArrangementSettingsEdit.Apply" /> and recorded as <see cref="MutateArrangementSettingsAction" />,
///     the dialog's own action.
/// </summary>
internal sealed class SetArrangementSettingsStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(SetArrangementSettingsStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var set = (SetArrangementSettingsStep)step;
        if (set.Change is null) return ChartOperationStepPlan.Refused(Codes.Malformed, "the step changes nothing");
        if (set.Arrangement.Resolve(project) is not { } arrangement)
        {
            return ChartOperationStepPlan.Refused(Codes.UnknownArrangement,
                $"there is no arrangement {set.Arrangement.Index} named \"{set.Arrangement.Name}\"");
        }

        if (ArrangementSettingsPlan.Fields(arrangement, set.Change, out var refusal) is not { } fields) return refusal!;
        if (ArrangementSettingsPlan.HighestString(arrangement) is var highest && highest >= fields.Strings)
        {
            return ChartOperationStepPlan.Refused(Codes.StringRange,
                $"a note of \"{arrangement.Name}\" is on string {highest}, so it keeps more than {fields.Strings} strings");
        }

        var before = ChartProjectCloner.CloneArrangement(arrangement, retainIdentities: true);
        var after = ChartProjectCloner.CloneArrangement(arrangement, retainIdentities: true);
        ArrangementSettingsEdit.Apply(after, fields);
        return ArrangementSettingsPlan.Same(arrangement, after)
            ? ChartOperationStepPlan.Refused(Codes.NoChange, $"\"{arrangement.Name}\" already has these settings")
            : new ChartOperationStepPlan(new MutateArrangementSettingsAction(arrangement, before, after, null), 1, null);
    }
}

/// <summary>
///     The <see cref="AddArrangementStep" /> on the allow-list: Project > New arrangement and its dialog's Save
///     (<see cref="ArrangementSettingsEdit.NewArrangement" />, <see cref="ArrangementSettingsEdit.Apply" />,
///     <see cref="AddArrangementAction" />). The editor stays on the arrangement it shows.
/// </summary>
internal sealed class AddArrangementStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(AddArrangementStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var add = (AddArrangementStep)step;
        if (add.Change is null) return ChartOperationStepPlan.Refused(Codes.Malformed, "the step carries no settings");
        var arrangement = ArrangementSettingsEdit.NewArrangement(project.Arrangements.Count);
        if (ArrangementSettingsPlan.Fields(arrangement, add.Change, out var refusal) is not { } fields) return refusal!;
        ArrangementSettingsEdit.Apply(arrangement, fields);
        return new ChartOperationStepPlan(new AddArrangementAction(null, project.Arrangements, arrangement), 1, null);
    }
}

/// <summary>
///     The <see cref="DeleteArrangementStep" /> on the allow-list: Project > Delete arrangement
///     (<see cref="ChartGenerationMaintenance.RemoveArrangement" /> on a project copy, written back as one snapshot step); the
///     last arrangement is refused.
/// </summary>
internal sealed class DeleteArrangementStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(DeleteArrangementStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var delete = (DeleteArrangementStep)step;
        if (delete.Arrangement.Resolve(project) is not { } arrangement)
        {
            return ChartOperationStepPlan.Refused(Codes.UnknownArrangement,
                $"there is no arrangement {delete.Arrangement.Index} named \"{delete.Arrangement.Name}\"");
        }

        var after = ChartProjectCloner.Clone(project, retainIdentities: true);
        return ChartGenerationMaintenance.RemoveArrangement(after, project.Arrangements.IndexOf(arrangement))
            ? TempoMapStepPlan.Snapshot(project, after, 1)
            : ChartOperationStepPlan.Refused(Codes.LastArrangement, $"\"{arrangement.Name}\" is the project's last arrangement");
    }
}

/// <summary>
///     The <see cref="ConvertArrangementTuningStep" /> on the allow-list: Arrangements > Convert tuning
///     (<see cref="TuningConversionService" />, added as <see cref="AddArrangementAction" />). The report's lines are the
///     plan's notes. The editor stays on the arrangement it shows.
/// </summary>
internal sealed class ConvertArrangementTuningStepPlanner : IChartOperationStepPlanner
{
    private const int MaxTuningStep = 24;

    public Type StepType => typeof(ConvertArrangementTuningStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var convert = (ConvertArrangementTuningStep)step;
        if (convert.Arrangement.Resolve(project) is not { } arrangement)
        {
            return ChartOperationStepPlan.Refused(Codes.UnknownArrangement,
                $"there is no arrangement {convert.Arrangement.Index} named \"{convert.Arrangement.Name}\"");
        }

        if (convert.NewName is { } name && string.IsNullOrWhiteSpace(name))
            return ChartOperationStepPlan.Refused(Codes.NameInvalid, "an arrangement needs a name");
        var target = new TuningConversionTarget(convert.Tuning.Count, convert.Tuning, convert.NewName);
        if (!target.IsValid || convert.Tuning.Any(s => Math.Abs(s) > MaxTuningStep))
        {
            return ChartOperationStepPlan.Refused(Codes.SettingRange,
                $"the tuning is 1 to {TuningConversionTarget.MaxStrings} offsets of -{MaxTuningStep} to {MaxTuningStep} semitones");
        }

        var anchors = new FretAnchorGenerationService();
        var fingering = new FingeringGenerationService();
        var result = new TuningConversionService(new RefretService(anchors, fingering), anchors, fingering).Convert(project, arrangement, target);
        return new ChartOperationStepPlan(new AddArrangementAction(null, project.Arrangements, result.Arrangement), 1, null)
        {
            Notes = [.. result.Report.Select(n => n.Describe())]
        };
    }
}

internal static class ArrangementSettingsPlan
{
    private const int MaxCapo = 24;
    private const double MaxCentOffset = 1200;
    private const int MaxStrings = 9;
    private const int MaxTuningStep = 24;

    /// <summary>
    ///     The dialog's fields for <paramref name="arrangement" /> with <paramref name="change" /> over them, held to the
    ///     dialog's ranges. A new tuning is a touched preset picker, so the tuning type follows the offsets.
    /// </summary>
    public static ArrangementSettingsFields? Fields(Arrangement arrangement, ArrangementSettingsChange change, out ChartOperationStepPlan? refusal)
    {
        refusal = Check(change);
        if (refusal is not null) return null;
        var fields = ArrangementSettingsEdit.Fields(arrangement);
        var type = change.Type ?? fields.Type;
        fields = fields with
        {
            Name = change.Name?.Trim() ?? fields.Name,
            Type = type,
            Subtype = change.Subtype ?? fields.Subtype,
            Capo = change.Capo ?? fields.Capo,
            CentOffset = change.CentOffset ?? fields.CentOffset
        };
        return change.Tuning is { } tuning
            ? fields with
            {
                Strings = tuning.Count,
                TuningSteps = [.. tuning],
                TuningPresetTouched = true,
                TuningPreset = ArrangementSettingsEdit.PresetFromOffsets(tuning, type == ArrangementType.Bass)
            }
            : fields;
    }

    /// <summary>The highest string (0-based) a note or chord of any level plays; -1 with none.</summary>
    public static int HighestString(Arrangement arrangement) => arrangement.Levels
        .SelectMany(l => l.Notes.Select(n => n.StringIndex).Concat(l.Chords.SelectMany(c => c.ChordNotes.Select(n => n.StringIndex))))
        .DefaultIfEmpty(-1).Max();

    /// <summary>Whether <paramref name="after" /> carries the settings of <paramref name="arrangement" /> unchanged.</summary>
    public static bool Same(Arrangement arrangement, Arrangement after) =>
        arrangement.Name == after.Name && arrangement.ArrangementType == after.ArrangementType && arrangement.Subtype == after.Subtype
        && arrangement.Capo == after.Capo && arrangement.CentOffset.Equals(after.CentOffset) && arrangement.StringCount == after.StringCount
        && arrangement.TuningType == after.TuningType
        && arrangement.TuningPitches.Select(t => t.Step).SequenceEqual(after.TuningPitches.Select(t => t.Step));

    private static ChartOperationStepPlan? Check(ArrangementSettingsChange change)
    {
        if (change.Name is { } name && string.IsNullOrWhiteSpace(name))
            return ChartOperationStepPlan.Refused(Codes.NameInvalid, "an arrangement needs a name");
        if (change.Type is { } type && (type == ArrangementType.Vocal || !Enum.IsDefined(type)))
            return ChartOperationStepPlan.Refused(Codes.Malformed, "the type is combo, rhythm, lead or bass");
        if (change.Subtype is { } subtype && !Enum.IsDefined(subtype))
            return ChartOperationStepPlan.Refused(Codes.Malformed, "the subtype is main, bonus or alternate");
        if (change.Capo is { } capo && (capo < 0 || capo > MaxCapo))
            return ChartOperationStepPlan.Refused(Codes.SettingRange, $"the capo is 0 to {MaxCapo}");
        if (change.CentOffset is { } cents && (!double.IsFinite(cents) || Math.Abs(cents) > MaxCentOffset))
            return ChartOperationStepPlan.Refused(Codes.SettingRange, $"the cent offset is -{MaxCentOffset} to {MaxCentOffset}");
        if (change.Tuning is { } tuning && (tuning.Count < 1 || tuning.Count > MaxStrings || tuning.Any(s => Math.Abs(s) > MaxTuningStep)))
            return ChartOperationStepPlan.Refused(Codes.SettingRange, $"the tuning is 1 to {MaxStrings} offsets of -{MaxTuningStep} to {MaxTuningStep} semitones");
        return null;
    }
}
