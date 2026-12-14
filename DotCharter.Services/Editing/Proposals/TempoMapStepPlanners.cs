using System.Globalization;
using DotCharter.Services.Editing.Tempo;
using DotCharter.Services.State;
using Codes = DotCharter.Services.Editing.Proposals.ChartProposalRejectionCodes;

namespace DotCharter.Services.Editing.Proposals;

/// <summary>
///     What the tempo-map steps share: each edits a copy of the project with the Tempo map menu's own pure entry
///     point, the copy is checked, and the step's action writes the copy into the project it was planned on (a project
///     snapshot, like the menu's). A step is refused on a locked beat map, when a beat would go before 0:00, and when a
///     beat would be faster than <see cref="MaxBpm" /> or slower than <see cref="MinBpm" /> where it was not already.
/// </summary>
internal static class TempoMapStepPlan
{
    /// <summary>The slowest tempo a step may leave.</summary>
    public const double MinBpm = 20.0;

    /// <summary>The fastest tempo a step may leave.</summary>
    public const double MaxBpm = 400.0;

    /// <summary>
    ///     Runs <paramref name="edit" /> on a copy of <paramref name="project" /> and checks the result; the edit returns how
    ///     many things it changed, or a refusal. A step whose chart moves with the grid names <paramref name="follow" />,
    ///     how it moves a beat position (<see cref="ChartGridTimeMap" />); one whose chart keeps its times leaves it null.
    /// </summary>
    public static ChartOperationStepPlan Rewrite(ChartProject project, Func<ChartProject, (int Changes, ChartOperationStepPlan? Refusal)> edit,
        Func<double, double>? follow = null)
    {
        if (project.IsBeatMapLocked) return ChartOperationStepPlan.Refused(Codes.BeatMapLocked, "the beat map is locked");
        if (project.Beats.Count < 2) return ChartOperationStepPlan.Refused(Codes.StepFailed, "the chart has no beat grid");

        var after = ChartProjectCloner.Clone(project, retainIdentities: true);
        var (changes, refusal) = edit(after);
        if (refusal is not null) return refusal;
        if (changes == 0) return ChartOperationStepPlan.Refused(Codes.NoChange, "the grid is already like that");
        if (after.Beats.Count > 0 && after.Beats[0].Time < -1e-6)
        {
            return ChartOperationStepPlan.Refused(Codes.BeforeZero,
                $"the first beat would be at {Seconds(after.Beats[0].Time)} s, before 0:00");
        }

        var before = OutOfRange(project.Beats);
        var result = OutOfRange(after.Beats);
        if (result.Count > before.Count)
        {
            var (measure, bpm) = result.First(r => !before.Contains(r));
            return ChartOperationStepPlan.Refused(Codes.TempoRange,
                $"measure {measure} would play at {bpm.ToString("0.#", CultureInfo.InvariantCulture)} BPM; the limits are {MinBpm:0} to {MaxBpm:0}");
        }

        var plan = Snapshot(project, after, changes);
        return follow is null ? plan : plan with { MapMs = ChartGridTimeMap.Following(project.Beats, after.Beats, follow) };
    }

    /// <summary>The step that writes <paramref name="after" /> (an edited copy of <paramref name="project" />) into the project.</summary>
    public static ChartOperationStepPlan Snapshot(ChartProject project, ChartProject after, int changes) =>
        new(new TempoMapRewriteAction(project, ChartProjectCloner.Clone(project, retainIdentities: true), after), changes, null);

    /// <summary>The 1-based measure each beat starts in, as the MCP tools count measures (a bar line starts one).</summary>
    public static List<int> MeasureStarts(IList<BeatMarker> beats)
    {
        var starts = new List<int>();
        for (var i = 0; i < beats.Count; i++)
        {
            if (beats[i].IsMeasure) starts.Add(i);
        }

        return starts;
    }

    public static string Seconds(double ms) => (ms / 1000.0).ToString("0.000", CultureInfo.InvariantCulture);

    /// <summary>Every beat whose spacing to the next is outside the limits, as (measure, quarter-note BPM).</summary>
    private static List<(int Measure, double Bpm)> OutOfRange(IList<BeatMarker> beats)
    {
        var found = new List<(int, double)>();
        var measure = 0;
        for (var i = 0; i + 1 < beats.Count; i++)
        {
            if (beats[i].IsMeasure) measure++;
            var spacing = beats[i + 1].Time - beats[i].Time;
            var denominator = beats[i].NoteDenominator > 0 ? beats[i].NoteDenominator : 4;
            var bpm = spacing > 0 ? 60000.0 * 4.0 / (denominator * spacing) : double.PositiveInfinity;
            if (bpm is < MinBpm or > MaxBpm) found.Add((Math.Max(1, measure), Math.Round(bpm, 1)));
        }

        return found;
    }

    /// <summary>
    ///     A tempo-map step: the project snapshot the Tempo map menu records, reconciled into the project the step was
    ///     planned on so earlier history keeps pointing at live objects (<see cref="ChartProjectRestorer" />).
    /// </summary>
    private sealed class TempoMapRewriteAction(ChartProject project, ChartProject before, ChartProject after) : IChartAction, ILinkPolicyAction
    {
        /// <summary>A whole-chart tool like the menu's (a project snapshot): linked copies that end up different are unlinked.</summary>
        public LinkPolicy LinkPolicy => LinkPolicy.UnlinkOnDivergence;

        public long EstimatedBytes { get; } =
            ChartProjectFootprint.EstimateHistoryBytes(before) + ChartProjectFootprint.EstimateHistoryBytes(after);

        public void Execute() => Restore(after);

        public void Undo() => Restore(before);

        private void Restore(ChartProject snapshot)
        {
            var external = new ProjectSnapshotExternalState(project, before, after);
            ChartProjectRestorer.Restore(project, snapshot);
            external.Restore(project);
        }
    }
}

/// <summary>
///     The <see cref="MoveBeatGridStep" /> on the allow-list: the whole-grid move of "Start M1 at" and Shift+drag
///     (<see cref="BeatGridShift.Apply" />), where every note keeps its time. Unlike the drag it is never cut short at 0:00:
///     a move that would put a beat there is refused.
/// </summary>
internal sealed class MoveBeatGridStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(MoveBeatGridStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var move = (MoveBeatGridStep)step;
        if (move.OffsetMs.HasValue == move.FirstMeasureAtMs.HasValue)
            return ChartOperationStepPlan.Refused(Codes.Malformed, "give either offsetMs or firstMeasureAtMs, not both or neither");
        var value = move.OffsetMs ?? move.FirstMeasureAtMs!.Value;
        if (!double.IsFinite(value) || Math.Abs(value) > 3_600_000)
            return ChartOperationStepPlan.Refused(Codes.Malformed, "the time is not a usable number of milliseconds");

        return TempoMapStepPlan.Rewrite(project, after =>
        {
            var starts = TempoMapStepPlan.MeasureStarts(after.Beats);
            var first = starts.Count > 0 ? after.Beats[starts[0]].Time : after.Beats[0].Time;
            var offset = move.OffsetMs ?? move.FirstMeasureAtMs!.Value - first;
            var (_, clamped) = BeatGridShift.LimitAtZero(after.Beats, offset);
            if (clamped)
            {
                return (0, ChartOperationStepPlan.Refused(Codes.BeforeZero,
                    $"moving the grid {TempoMapStepPlan.Seconds(offset)} s puts the first beat before 0:00 (it is at {TempoMapStepPlan.Seconds(after.Beats[0].Time)} s)"));
            }

            var result = BeatGridShift.Apply(after, offset);
            return (result.Applied ? after.Beats.Count : 0, null);
        });
    }
}

/// <summary>
///     The <see cref="AddMeasuresStep" /> on the allow-list: Tempo map ▸ Add measures at start
///     (<see cref="TempoMapBeats.PrependBeats" /> with every position moved by the added beats, so the chart keeps its
///     times) or at end (<see cref="TempoMapBeats.AppendMeasures(ChartProject, int)" />). At the start only whole measures that fit before
///     the first beat may be added; asking for more is refused, never cut short.
/// </summary>
internal sealed class AddMeasuresStepPlanner : IChartOperationStepPlanner
{
    /// <summary>The most measures one step may add.</summary>
    private const int MaxMeasures = 1000;

    public Type StepType => typeof(AddMeasuresStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var add = (AddMeasuresStep)step;
        if (add.Count is < 1 or > MaxMeasures)
            return ChartOperationStepPlan.Refused(Codes.Malformed, $"count must be 1 to {MaxMeasures}");

        return TempoMapStepPlan.Rewrite(project, after =>
        {
            if (!add.AtStart) return (TempoMapBeats.AppendMeasures(after, add.Count) > 0 ? add.Count : 0, null);

            var fit = TempoMapBeats.MeasuresThatFitBeforeFirstBeat(after);
            if (add.Count > fit)
            {
                return (0, ChartOperationStepPlan.Refused(Codes.BeforeZero,
                    $"only {fit} whole measure(s) fit before the first beat at {TempoMapStepPlan.Seconds(after.Beats[0].Time)} s"));
            }

            var beatCount = add.Count * Math.Max(1, after.Beats[0].BeatsInMeasure);
            TempoMapBeats.PrependBeats(after, beatCount);
            ChartProjectPositions.ShiftAll(after, new FractionalPosition(beatCount));
            return (add.Count, null);
        });
    }
}

/// <summary>
///     The <see cref="SetMeasureTempoStep" /> on the allow-list: the measures in the range get the tempo on every beat and
///     are spaced by it; the beats after the range keep their own spacing and move with it. The chart is placed by beat,
///     so it follows the grid, as a tempo edit in the editor does. Times in milliseconds (bookmarks, annotations) stay.
/// </summary>
internal sealed class SetMeasureTempoStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(SetMeasureTempoStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var tempo = (SetMeasureTempoStep)step;
        if (!double.IsFinite(tempo.Bpm) || tempo.Bpm < TempoMapStepPlan.MinBpm || tempo.Bpm > TempoMapStepPlan.MaxBpm)
        {
            return ChartOperationStepPlan.Refused(Codes.TempoRange,
                $"{tempo.Bpm.ToString(CultureInfo.InvariantCulture)} BPM is outside {TempoMapStepPlan.MinBpm:0} to {TempoMapStepPlan.MaxBpm:0}");
        }

        var measures = TempoMapStepPlan.MeasureStarts(project.Beats).Count;
        if (tempo.FromMeasure < 1 || tempo.ToMeasure < tempo.FromMeasure || tempo.ToMeasure > measures)
            return ChartOperationStepPlan.Refused(Codes.StepFailed, $"measures {tempo.FromMeasure} to {tempo.ToMeasure} are not in 1 to {measures}");

        return TempoMapStepPlan.Rewrite(project, after =>
        {
            var beats = after.Beats;
            var starts = TempoMapStepPlan.MeasureStarts(beats);
            var first = starts[tempo.FromMeasure - 1];
            var end = tempo.ToMeasure < starts.Count ? starts[tempo.ToMeasure] : beats.Count;
            var old = beats.Select(b => b.Time).ToList();
            var changed = false;
            for (var i = first; i < end; i++)
            {
                changed |= Math.Abs(beats[i].Bpm - tempo.Bpm) > 1e-9;
                beats[i].Bpm = tempo.Bpm;
            }

            for (var i = first + 1; i < beats.Count; i++)
            {
                var previous = beats[i - 1];
                var spacing = i - 1 < end
                    ? 60000.0 / tempo.Bpm * 4.0 / (previous.NoteDenominator > 0 ? previous.NoteDenominator : 4)
                    : old[i] - old[i - 1];
                beats[i].Time = previous.Time + spacing;
                changed |= Math.Abs(beats[i].Time - old[i]) > 1e-6;
            }

            return (changed ? tempo.ToMeasure - tempo.FromMeasure + 1 : 0, null);
        }, ChartGridTimeMap.Same);
    }
}
