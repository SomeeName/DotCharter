using System.Globalization;
using DotCharter.Services.Editing.Tempo;
using Codes = DotCharter.Services.Editing.Proposals.ChartProposalRejectionCodes;

namespace DotCharter.Services.Editing.Proposals;

/// <summary>The <see cref="FermataStep" /> on the allow-list: Beat > Fermata, then the spacing pass the dialog runs.</summary>
internal sealed class FermataStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(FermataStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var fermata = (FermataStep)step;
        if (BeatStepPlan.Missing(project, fermata.Beat) is { } missing) return missing;
        if (fermata.ExtraMs.HasValue == fermata.Factor.HasValue)
            return ChartOperationStepPlan.Refused(Codes.Malformed, "give the extra time either in ms or as a factor, not both");

        return TempoMapStepPlan.Rewrite(project, after =>
        {
            var extra = fermata.ExtraMs ?? FermataEdit.ExtraMsForFactor(after.Beats, fermata.Beat, fermata.Factor ?? 1);
            var result = FermataEdit.Apply(after.Beats, fermata.Beat, extra, fermata.KeepLaterBeatsInPlace);
            if (result == FermataEditResult.Applied)
            {
                BeatStepPlan.Enforce(after, fermata.Config);
                return (1, null);
            }

            return (0, ChartOperationStepPlan.Refused(Codes.Malformed, result switch
            {
                FermataEditResult.NoSuchBeat => "the last beat has no length to hold",
                FermataEditResult.BadLength => $"the extra time must be more than 0 and at most {FermataEdit.MaxExtraMs:0} ms",
                FermataEditResult.NothingToHold => "there is no anchor or bar line after the next beat to keep in place",
                _ => "the beats up to the next anchor or bar line have no room left"
            }));
        }, ChartGridTimeMap.Same);
    }
}

/// <summary>What the single-beat steps share: finding the beat a step names.</summary>
internal static class BeatStepPlan
{
    /// <summary>A refusal when <paramref name="beat" /> is not a beat of <paramref name="project" />, else null.</summary>
    public static ChartOperationStepPlan? Missing(ChartProject project, int beat) =>
        beat < 0 || beat >= project.Beats.Count
            ? ChartOperationStepPlan.Refused(Codes.OffGrid, $"there is no beat {beat}; the grid has beats 0 to {project.Beats.Count - 1}")
            : null;

    /// <summary>The spacing pass the editor runs after a beat drag or the Beat dialog, on the edited copy.</summary>
    public static void Enforce(ChartProject after, AppConfig config) => ChartSpacingEnforcer.EnforceProject(after, config);

    /// <summary>An anchor-flag edit over measures <paramref name="from" /> to <paramref name="to" />; the count is the beats it changed.</summary>
    public static ChartOperationStepPlan Anchors(ChartProject project, int? from, int? to, Func<IList<BeatMarker>, int, int, int> edit)
    {
        if (BeatAnchorEdit.Span(project.Beats, from, to) is not { } span)
        {
            var measures = TempoMapStepPlan.MeasureStarts(project.Beats).Count;
            return ChartOperationStepPlan.Refused(Codes.StepFailed, $"measures {from ?? 1} to {to ?? measures} are not in 1 to {measures}");
        }

        return TempoMapStepPlan.Rewrite(project, after => (edit(after.Beats, span.First, span.End), null), ChartGridTimeMap.Same);
    }

    public static string Ms(double ms) => ms.ToString("0.#", CultureInfo.InvariantCulture);
}

/// <summary>
///     The <see cref="MoveBeatStep" /> on the allow-list: the beat drag's commit (<see cref="TempoMapRecalculator.Recalculate" />)
///     with the drag's own limits (<see cref="BeatDragBounds" />), followed by the spacing pass the drag runs. A time the drag
///     would clamp is refused, never cut short.
/// </summary>
internal sealed class MoveBeatStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(MoveBeatStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var move = (MoveBeatStep)step;
        if (!double.IsFinite(move.ToMs)) return ChartOperationStepPlan.Refused(Codes.Malformed, "toMs is not a usable number of milliseconds");
        if (BeatStepPlan.Missing(project, move.Beat) is { } missing) return missing;

        return TempoMapStepPlan.Rewrite(project, after =>
        {
            var original = TempoMapRecalculator.Snapshot([.. after.Beats]);
            var (lower, upper) = BeatDragBounds.ComputeBounds(original, move.Beat);
            if (move.ToMs < lower - 1e-6 || move.ToMs > upper + 1e-6)
            {
                return (0, ChartOperationStepPlan.Refused(Codes.OffGrid,
                    $"beat {move.Beat} may move between {BeatStepPlan.Ms(lower)} and {BeatStepPlan.Ms(upper)} ms, as a drag allows"));
            }

            if (Math.Abs(original[move.Beat].Time - move.ToMs) < 1e-6) return (0, null);
            TempoMapRecalculator.Recalculate(after.Beats, original, move.Beat, move.ToMs);
            BeatStepPlan.Enforce(after, move.Config);
            return (1, null);
        }, ChartGridTimeMap.Same);
    }
}

/// <summary>
///     The <see cref="SetBeatStep" /> on the allow-list: the Beat dialog's Save (<see cref="BeatPropertiesEdit.Apply" />) on one
///     beat, followed by the spacing pass the dialog runs.
/// </summary>
internal sealed class SetBeatStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(SetBeatStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var set = (SetBeatStep)step;
        if (Refusal(set) is { } refused) return refused;
        if (BeatStepPlan.Missing(project, set.Beat) is { } missing) return missing;

        return TempoMapStepPlan.Rewrite(project, after =>
        {
            var old = TempoMapRecalculator.Snapshot([.. after.Beats]);
            Apply(set, old, after.Beats);
            var changed = after.Beats.Select((b, i) => !BeatsEqual(b, old[i])).Any(c => c);
            if (!changed) return (0, null);
            BeatStepPlan.Enforce(after, set.Config);
            return (1, null);
        }, ChartGridTimeMap.Same);
    }

    private static ChartOperationStepPlan? Refusal(SetBeatStep set)
    {
        if (set.Bpm is { } bpm && (!double.IsFinite(bpm) || bpm < TempoMapStepPlan.MinBpm || bpm > TempoMapStepPlan.MaxBpm))
        {
            return ChartOperationStepPlan.Refused(Codes.TempoRange,
                $"{bpm.ToString(CultureInfo.InvariantCulture)} BPM is outside {TempoMapStepPlan.MinBpm:0} to {TempoMapStepPlan.MaxBpm:0}");
        }

        if (set.BeatsInMeasure is < 1 or > 32 || set.NoteDenominator is { } d && d is not (1 or 2 or 4 or 8 or 16 or 32))
            return ChartOperationStepPlan.Refused(Codes.Malformed, "beatsInMeasure must be 1 to 32 and noteDenominator 1, 2, 4, 8, 16 or 32");
        var anyField = (set.Bpm ?? set.BeatsInMeasure ?? set.NoteDenominator ?? (object?)set.Anchor ?? set.Progressive) != null;
        if (!anyField && !set.DeleteTempoPoint)
        {
            return ChartOperationStepPlan.Refused(Codes.Malformed,
                "give at least one of bpm, beatsInMeasure, noteDenominator, anchor, progressive and deleteTempoPoint");
        }

        return set.DeleteTempoPoint && anyField
            ? ChartOperationStepPlan.Refused(Codes.Malformed, "deleteTempoPoint takes no other field but keepLaterBeats")
            : null;
    }

    private static void Apply(SetBeatStep set, IReadOnlyList<BeatMarker> old, IList<BeatMarker> beats)
    {
        if (set.DeleteTempoPoint)
        {
            TempoLaneEdit.DeletePoint(beats, set.Beat, set.KeepLaterBeats);
            return;
        }

        var beat = old[set.Beat];
        var transition = set.Progressive is { } progressive
            ? progressive ? TempoTransition.Progressive : TempoTransition.Constant
            : (TempoTransition?)null;
        var properties = new BeatProperties(set.Bpm ?? beat.Bpm, set.BeatsInMeasure ?? beat.BeatsInMeasure,
            set.NoteDenominator ?? beat.NoteDenominator, set.Anchor ?? beat.IsAnchor, transition, set.KeepLaterBeats);
        BeatPropertiesEdit.Apply(old, beats, set.Beat, properties, new TempoService());
    }

    private static bool BeatsEqual(BeatMarker a, BeatMarker b) =>
        Math.Abs(a.Time - b.Time) < 1e-6 && Math.Abs(a.Bpm - b.Bpm) < 1e-9 && a.IsAnchor == b.IsAnchor && a.HasFermata == b.HasFermata && a.IsMeasure == b.IsMeasure &&
        a.BeatsInMeasure == b.BeatsInMeasure && a.NoteDenominator == b.NoteDenominator;
}

/// <summary>The <see cref="TempoRampStep" /> on the allow-list: Tempo map > Tempo ramp, then the spacing pass the dialog runs.</summary>
internal sealed class TempoRampStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(TempoRampStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var ramp = (TempoRampStep)step;
        foreach (var bpm in new[] { ramp.Bpm, ramp.StartBpm ?? ramp.Bpm })
        {
            if (!double.IsFinite(bpm) || bpm < TempoMapStepPlan.MinBpm || bpm > TempoMapStepPlan.MaxBpm)
            {
                return ChartOperationStepPlan.Refused(Codes.TempoRange,
                    $"{bpm.ToString(CultureInfo.InvariantCulture)} BPM is outside {TempoMapStepPlan.MinBpm:0} to {TempoMapStepPlan.MaxBpm:0}");
            }
        }

        if ((BeatStepPlan.Missing(project, ramp.StartBeat) ?? BeatStepPlan.Missing(project, ramp.EndBeat)) is { } missing) return missing;
        if (ramp.EndBeat <= ramp.StartBeat) return ChartOperationStepPlan.Refused(Codes.Malformed, "the end beat must come after the start beat");

        return TempoMapStepPlan.Rewrite(project, after =>
        {
            var old = TempoMapRecalculator.Snapshot([.. after.Beats]);
            TempoRampEdit.Apply(after.Beats, ramp.StartBeat, ramp.EndBeat, ramp.Bpm, new TempoService(), ramp.StartBpm);
            if (!after.Beats.Where((b, i) => !BeatsEqual(b, old[i])).Any()) return (0, null);
            BeatStepPlan.Enforce(after, ramp.Config);
            return (ramp.EndBeat - ramp.StartBeat, null);
        }, ChartGridTimeMap.Same);
    }

    private static bool BeatsEqual(BeatMarker a, BeatMarker b) =>
        Math.Abs(a.Time - b.Time) < 1e-6 && Math.Abs(a.Bpm - b.Bpm) < 1e-9 && a.IsAnchor == b.IsAnchor;
}

/// <summary>The <see cref="AnchorMeasuresStep" /> on the allow-list: Tempo map > Anchor every measure over the measures it names.</summary>
internal sealed class AnchorMeasuresStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(AnchorMeasuresStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var anchor = (AnchorMeasuresStep)step;
        return BeatStepPlan.Anchors(project, anchor.FromMeasure, anchor.ToMeasure, BeatAnchorEdit.AnchorMeasures);
    }
}

/// <summary>The <see cref="ClearAnchorsStep" /> on the allow-list: Tempo map > Remove all anchors over the measures it names.</summary>
internal sealed class ClearAnchorsStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(ClearAnchorsStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var clear = (ClearAnchorsStep)step;
        return BeatStepPlan.Anchors(project, clear.FromMeasure, clear.ToMeasure, BeatAnchorEdit.ClearAnchors);
    }
}

/// <summary>The <see cref="InsertBeatStep" /> on the allow-list: Tempo map > Insert beat (<see cref="TempoMapBeats.InsertBeat" />) at the named beat.</summary>
internal sealed class InsertBeatStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(InsertBeatStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var insert = (InsertBeatStep)step;
        return BeatStepPlan.Missing(project, insert.Beat) ?? TempoMapStepPlan.Rewrite(project, after =>
        {
            TempoMapBeats.InsertBeat(after, insert.Beat);
            return (1, null);
        }, ChartGridTimeMap.From(insert.Beat, 1));
    }
}

/// <summary>The <see cref="RemoveBeatStep" /> on the allow-list: Tempo map > Remove beat (<see cref="TempoMapBeats.RemoveBeat" />) at the named beat.</summary>
internal sealed class RemoveBeatStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(RemoveBeatStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var remove = (RemoveBeatStep)step;
        if (BeatStepPlan.Missing(project, remove.Beat) is { } missing) return missing;
        if (project.Beats.Count <= 2) return ChartOperationStepPlan.Refused(Codes.StepFailed, "the grid needs at least two beats");
        return TempoMapStepPlan.Rewrite(project, after =>
        {
            TempoMapBeats.RemoveBeat(after, remove.Beat);
            return (1, null);
        }, ChartGridTimeMap.From(remove.Beat + 1, -1));
    }
}

/// <summary>
///     The <see cref="InsertMeasuresStep" /> on the allow-list: Tempo map > Insert measures at playhead
///     (<see cref="TempoMapBeats.InsertMeasuresBefore" /> at the bar's own <see cref="TempoMapBeats.BarTempo" />), with the
///     chart from that bar on moved by the added beats, as the menu does.
/// </summary>
internal sealed class InsertMeasuresStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(InsertMeasuresStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var insert = (InsertMeasuresStep)step;
        if (insert.Count is < 1 or > InsertMeasuresStep.MaxMeasures)
            return ChartOperationStepPlan.Refused(Codes.Malformed, $"count must be 1 to {InsertMeasuresStep.MaxMeasures}");
        var measures = TempoMapStepPlan.MeasureStarts(project.Beats).Count;
        if (insert.BeforeMeasure < 1 || insert.BeforeMeasure > measures)
            return ChartOperationStepPlan.Refused(Codes.StepFailed, $"measure {insert.BeforeMeasure} is not in 1 to {measures}");

        var barStart = TempoMapStepPlan.MeasureStarts(project.Beats)[insert.BeforeMeasure - 1];
        var added = 0;
        return TempoMapStepPlan.Rewrite(project, after =>
        {
            added = TempoMapBeats.InsertMeasuresBefore(after, barStart, insert.Count, TempoMapBeats.BarTempo(after, barStart));
            ChartProjectPositions.ShiftFromBeat(after, barStart, added);
            return (insert.Count, null);
        }, beat => ChartGridTimeMap.From(barStart, added)(beat));
    }
}

/// <summary>
///     The <see cref="RemoveMeasuresStep" /> on the allow-list: Tempo map > Remove beat (<see cref="TempoMapBeats.RemoveBeat" />)
///     on each beat of the measures, from the last beat back, so the bars around them keep their lines and lengths.
/// </summary>
internal sealed class RemoveMeasuresStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(RemoveMeasuresStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var remove = (RemoveMeasuresStep)step;
        var starts = TempoMapStepPlan.MeasureStarts(project.Beats);
        if (remove.FromMeasure < 1 || remove.ToMeasure < remove.FromMeasure || remove.ToMeasure > starts.Count)
            return ChartOperationStepPlan.Refused(Codes.StepFailed, $"measures {remove.FromMeasure} to {remove.ToMeasure} are not in 1 to {starts.Count}");
        var first = starts[remove.FromMeasure - 1];
        var end = remove.ToMeasure < starts.Count ? starts[remove.ToMeasure] : project.Beats.Count;
        if (project.Beats.Count - (end - first) < 2)
            return ChartOperationStepPlan.Refused(Codes.StepFailed, "the grid needs at least two beats left");

        return TempoMapStepPlan.Rewrite(project, after =>
        {
            for (var beat = end - 1; beat >= first; beat--) TempoMapBeats.RemoveBeat(after, beat);
            return (remove.ToMeasure - remove.FromMeasure + 1, null);
        }, ChartGridTimeMap.From(end, first - end));
    }
}
