using DotCharter.Services.Editing.ChordShapes;
using DotCharter.Services.Editing.Fingering;
using DotCharter.Services.Editing.Fixing;
using DotCharter.Services.Editing.Maintenance;
using DotCharter.Services.State;
using Codes = DotCharter.Services.Editing.Proposals.ChartProposalRejectionCodes;

namespace DotCharter.Services.Editing.Proposals;

/// <summary>What the chord steps share: the arrangement and level a span names, and the sounds in it, or the refusal.</summary>
internal static class ChordStepPlan
{
    public static (Arrangement Arrangement, ChartLevel Level)? Resolve(ChartProject project, ChordStepSpan span, out ChartOperationStepPlan? refusal)
    {
        refusal = null;
        if (span.End <= span.Start)
        {
            refusal = ChartOperationStepPlan.Refused(Codes.Malformed, "the range ends before it starts");
            return null;
        }

        return Resolve(project, span.Arrangement, span.Level, out refusal);
    }

    /// <summary>The arrangement and its level (the hardest when <paramref name="levelIndex" /> is null), or the refusal.</summary>
    public static (Arrangement Arrangement, ChartLevel Level)? Resolve(ChartProject project, ChartArrangementTarget target, int? levelIndex,
        out ChartOperationStepPlan? refusal)
    {
        if (FixStepPlan.Resolve(project, target, out refusal) is not { } arrangement) return null;
        var level = levelIndex is not { } index
            ? ChartLevels.Hardest(arrangement)
            : index >= 0 && index < arrangement.Levels.Count ? arrangement.Levels[index] : null;
        if (level is null)
        {
            refusal = ChartOperationStepPlan.Refused(Codes.Malformed,
                $"\"{arrangement.Name}\" has no level {levelIndex}; it has {arrangement.Levels.Count}");
            return null;
        }

        return (arrangement, level);
    }

    public static bool In(ChordStepSpan span, FractionalPosition position) => position >= span.Start && position < span.End;

    public static List<GuitarNote> Notes(ChartLevel level, ChordStepSpan span) => [.. level.Notes.Where(n => In(span, n.Position))];

    public static ChartOperationStepPlan Nothing(ChordStepSpan span, string what) =>
        ChartOperationStepPlan.Refused(Codes.NoChange, $"there is {what} in \"{span.Arrangement.Name}\" in that range");
}

/// <summary>
///     The <see cref="PowerChordStep" /> on the allow-list: the editor's Power chord verb
///     (<see cref="ChordConversions.PowerChords" />, the same plan) over the single notes of the span.
/// </summary>
internal sealed class PowerChordStepPlanner(IChordNamingPolicy policy) : IChartOperationStepPlanner
{
    public Type StepType => typeof(PowerChordStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var power = (PowerChordStep)step;
        if (ChordStepPlan.Resolve(project, power.Span, out var refusal) is not var (arrangement, level)) return refusal!;

        var plan = ChordConversions.PowerChords(policy, arrangement, level, ChordStepPlan.Notes(level, power.Span), power.Big,
            ArrangementFingeringStyle.OfSong(project, arrangement));
        return plan is null
            ? ChordStepPlan.Nothing(power.Span, "no single note that can root a power chord")
            : new ChartOperationStepPlan(plan.Action, plan.NewChords.Count, null);
    }
}

/// <summary>
///     The <see cref="MergeIntoChordsStep" /> on the allow-list: the editor's Merge into chords verb
///     (<see cref="ChordConversions.MergeIntoChords" />) over the single notes of the span.
/// </summary>
internal sealed class MergeIntoChordsStepPlanner(IChordNamingPolicy policy) : IChartOperationStepPlanner
{
    public Type StepType => typeof(MergeIntoChordsStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var merge = (MergeIntoChordsStep)step;
        if (ChordStepPlan.Resolve(project, merge.Span, out var refusal) is not var (arrangement, level)) return refusal!;

        var plan = ChordConversions.MergeIntoChords(policy, arrangement, level, ChordStepPlan.Notes(level, merge.Span),
            ArrangementFingeringStyle.OfSong(project, arrangement));
        return plan is null
            ? ChordStepPlan.Nothing(merge.Span, "no position with two or more single notes")
            : new ChartOperationStepPlan(plan.Action, plan.NewChords.Count, null);
    }
}

/// <summary>
///     The <see cref="SplitChordsStep" /> on the allow-list: the editor's Split chords verb
///     (<see cref="ChordConversions.SplitIntoNotes" />) over the chords of the span.
/// </summary>
internal sealed class SplitChordsStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(SplitChordsStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var split = (SplitChordsStep)step;
        if (ChordStepPlan.Resolve(project, split.Span, out var refusal) is not var (_, level)) return refusal!;

        var plan = ChordConversions.SplitIntoNotes(level, level.Chords.Where(c => ChordStepPlan.In(split.Span, c.Position)).ToList());
        return plan is null
            ? ChordStepPlan.Nothing(split.Span, "no chord")
            : new ChartOperationStepPlan(plan.Action, plan.Chords, null);
    }
}

/// <summary>
///     The <see cref="MutedStrumsToChordsStep" /> on the allow-list: the editor's Muted strums to chord verb
///     (<see cref="MutedStrumChords.Plan" />, the same plan) with the span's notes as the candidates.
/// </summary>
internal sealed class MutedStrumsToChordsStepPlanner(IChordNamingPolicy policy) : IChartOperationStepPlanner
{
    public Type StepType => typeof(MutedStrumsToChordsStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var muted = (MutedStrumsToChordsStep)step;
        if (ChordStepPlan.Resolve(project, muted.Span, out var refusal) is not var (arrangement, level)) return refusal!;

        var plan = MutedStrumChords.Plan(policy, arrangement, level, ChordStepPlan.Notes(level, muted.Span).ToHashSet(),
            p => ChordStepPlan.In(muted.Span, p), ArrangementFingeringStyle.OfSong(project, arrangement));
        return plan.Action is { } action
            ? new ChartOperationStepPlan(action, plan.Converted, null)
            : ChordStepPlan.Nothing(muted.Span, "no muted strum after a chord");
    }
}

/// <summary>
///     The <see cref="RemoveDoubleStopNamesStep" /> on the allow-list: Remove double-stop chord names
///     (<see cref="DoubleStopChordNames.Strip(ChartProject, DoubleStopNameOptions)" />) on a copy of the project, written
///     back as the menu's project snapshot (<see cref="LinkPolicy.UnlinkOnDivergence" />). It always runs, as the menu
///     tool does; only the power-chord exemption comes from the settings.
/// </summary>
internal sealed class RemoveDoubleStopNamesStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(RemoveDoubleStopNamesStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var names = (RemoveDoubleStopNamesStep)step;
        var after = ChartProjectCloner.Clone(project, retainIdentities: true);
        var cleared = DoubleStopChordNames.Strip(after, new DoubleStopNameOptions(Suppress: true, KeepPowerChordNames: names.KeepPowerChordNames));
        return cleared == 0
            ? ChartOperationStepPlan.Refused(Codes.NoChange, "no two-string shape carries a name to clear")
            : TempoMapStepPlan.Snapshot(project, after, cleared);
    }
}
